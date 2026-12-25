using ShopFlow.ReadModels;
using ShopFlow.Shop;

// Five simulated services in ONE process: Ordering, Payment, Fulfilment, Catalog, Customers. Every call to one of them really goes
// over HTTP and waits Shop:LatencyMs (+ up to 50%), the time a normal service needs with its own database.
//   dotnet run --project src/ShopFlow.Shop
var builder = WebApplication.CreateBuilder(args);
if (builder.Configuration["urls"] is null) builder.WebHost.UseUrls("http://localhost:5220");
var latency = builder.Configuration.GetValue("Shop:LatencyMs", 25);

builder.Services.AddSingleton(_ => new ShopData(builder.Configuration.GetValue("Shop:Orders", 20_000)));
builder.Services.AddSingleton(_ => new ReadModelSet(builder.Configuration.GetSection("ReadModel").Get<ReadModelOptions>() ?? new ReadModelOptions()));
builder.Services.AddSingleton(s => { var o = s.GetRequiredService<ReadModelSet>().Options; return new OrderPublisher(o.BootstrapServers, o.Topic); });
builder.Services.AddHttpClient<ShopClient>(http => http.BaseAddress = new Uri(builder.Configuration["Shop:Url"] ?? "http://localhost:5220"));
builder.Logging.AddFilter("System.Net.Http", LogLevel.Warning).AddFilter("Microsoft.AspNetCore", LogLevel.Warning);

var app = builder.Build();
app.Services.GetRequiredService<ShopData>();        // build the data now, not inside the first request

app.Use(async (context, next) =>
{
    var service = context.Request.Path.Value!.Split('/')[1];
    if (latency > 0 && service is "ordering" or "payment" or "fulfilment" or "catalog" or "customers")
        await Task.Delay(Random.Shared.Next(latency, latency * 3 / 2 + 1), context.RequestAborted);
    await next();
});

// ---- the five services: read. No list longer than 100 ids, like most real APIs.
static bool TooMany(string? ids) => ids?.Count(c => c == ',') >= ShopClient.MaxIds;
static string[] Ids(string? ids) => ids?.Split(',', StringSplitOptions.RemoveEmptyEntries) ?? [];

app.MapGet("/ordering/orders", (ShopData data, string? customerId, string? ids, int? take) =>
    TooMany(ids) ? Results.BadRequest() : Results.Ok(customerId is not null ? data.OrdersOf(customerId, Math.Min(take ?? 20, 100)) : data.Orders(Ids(ids))));
app.MapGet("/payment/payments", (ShopData data, string? orderIds) => TooMany(orderIds) ? Results.BadRequest() : Results.Ok(data.Payments(Ids(orderIds))));
app.MapGet("/fulfilment/shipments", (ShopData data, string? orderIds, string? carrier, int? skip, int? take) =>
    TooMany(orderIds) ? Results.BadRequest() : carrier is not null ? Results.Ok(data.ShipmentsBy(carrier, skip ?? 0, Math.Min(take ?? 100, 100))) : Results.Ok(data.Shipments(Ids(orderIds))));
app.MapGet("/catalog/products", (ShopData data, string? skus) => TooMany(skus) ? Results.BadRequest() : Results.Ok(data.Products(Ids(skus))));
app.MapGet("/customers", (string? ids) => TooMany(ids) ? Results.BadRequest() : Results.Ok(Ids(ids).Select(ToDto)));
app.MapGet("/customers/{id}", (string id) => ToDto(id));
static CustomerDto ToDto(string id) { var c = SampleOrders.Customer(SampleOrders.NumberOf(id)); return new CustomerDto(id, c.Person.Name, c.Person.Phone); }

// ---- the page, composed from the five services
app.MapGet("/composed/customers/{id}/orders", (string id, ShopClient shop, string? mode, int? take, CancellationToken ct) =>
    mode == "naive" ? HistoryComposer.NaiveAsync(shop, id, take ?? 20, ct) : HistoryComposer.BatchedAsync(shop, id, take ?? 20, ct));
app.MapGet("/composed/orders", (string paymentMethod, string carrier, ShopClient shop, int? take, CancellationToken ct) =>
    HistoryComposer.GridAsync(shop, paymentMethod, carrier, take ?? 20, ct));

// ---- Ordering: write. Every answer carries the version of the order, the token for "read your own writes".
// Memory first, then Kafka: when the process dies in between, the event is lost. Lab 11 (outbox) closes that hole.
app.MapPost("/orders", async (PlaceOrder command, ShopData data, ReadModelSet models, OrderPublisher publisher, CancellationToken ct) =>
{
    var order = data.Place(command.CustomerId, command.Sku, command.Quantity);
    return Results.Created($"/orders/{order.OrderId}", await PublishAsync(order, OrderEventType.OrderPlaced, models, publisher, ct));
});
app.MapPost("/orders/{id}/pay", async (string id, ShopData data, ReadModelSet models, OrderPublisher publisher, CancellationToken ct) =>
    data.Change(id, o => o.PaidAt is null ? o with { PaidAt = DateTimeOffset.UtcNow, PaymentMethod = "card" } : null) is { } order
        ? Results.Ok(await PublishAsync(order, OrderEventType.OrderPaid, models, publisher, ct)) : Results.Conflict());
app.MapPost("/orders/{id}/ship", async (string id, ShopData data, ReadModelSet models, OrderPublisher publisher, CancellationToken ct) =>
    data.Change(id, o => o is { PaidAt: not null, ShippedAt: null } ? o with { ShippedAt = DateTimeOffset.UtcNow, Carrier = "GHN", TrackingCode = $"GHN-{id}" } : null) is { } order
        ? Results.Ok(await PublishAsync(order, OrderEventType.OrderShipped, models, publisher, ct)) : Results.Conflict());

app.Run();

static async Task<PlacedOrder> PublishAsync(SampleOrder order, OrderEventType type, ReadModelSet models, OrderPublisher publisher, CancellationToken ct)
{
    var customer = SampleOrders.Customer(SampleOrders.NumberOf(order.CustomerId));
    var key = (await models.Vault.GetOrCreateKeysAsync([customer.Id], ct))[customer.Id];
    var e = order.ToEvents(customer, key).First(e => e.Type == type);
    await publisher.PublishAsync(e, ct);
    return new PlacedOrder(order.OrderId, order.CustomerId, e.Sequence, type.ToString()["Order".Length..], order.Amount, order.PlacedAt, order.Lines);
}

public sealed record PlaceOrder(string CustomerId, string Sku, int Quantity);
public sealed record PlacedOrder(string OrderId, string CustomerId, int Version, string Status, decimal Amount, DateTimeOffset PlacedAt, IReadOnlyList<OrderLine> Lines);
public partial class Program;
