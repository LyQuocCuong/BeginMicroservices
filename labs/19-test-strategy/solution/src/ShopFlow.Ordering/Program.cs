using System.Text.Json;
using Polly.Timeout;
using ShopFlow.Messaging;
using ShopFlow.Ordering;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddNpgsqlDataSource(builder.Configuration.GetConnectionString("database") ?? throw new InvalidOperationException("ConnectionStrings:database is missing"));
var catalog = builder.Services.AddTransient<WholeAnswer>().AddHttpClient<CatalogClient>(c => c.BaseAddress = new Uri(builder.Configuration["Catalog:Url"]!));
catalog.AddResilienceHandler("catalog", CatalogClient.Patience);
catalog.AddHttpMessageHandler<WholeAnswer>();   // after the line above = inside of it
builder.Services.AddSingleton(TimeProvider.System).AddBus(builder.Configuration).AddSingleton<OrderBook>()
    .AddHostedService<OutboxSender>().AddHostedService<PaymentListener>().AddHostedService<UnpaidOrders>();

var app = builder.Build();
await app.Services.GetRequiredService<OrderBook>().CreateAsync();

app.MapGet("/health", () => "ok");
app.MapPost("/orders", async (PlaceOrder request, CatalogClient catalog, OrderBook book, TimeProvider clock, CancellationToken ct) =>
{
    if (request.Quantity is < 1 or > 1000) return Results.Problem("The quantity must be between 1 and 1000.", statusCode: 400);
    ProductInfo? product;
    try { product = await catalog.FindAsync(request.Sku, ct); }
    catch (Exception ex) when (ex is HttpRequestException or TimeoutRejectedException or JsonException) { return Results.Problem("We cannot look up the price now. Please try again.", statusCode: 503); }
    if (product is null) return Results.Problem($"There is no product {request.Sku}.", statusCode: 422);

    var order = new Order(Guid.CreateVersion7(), request.CustomerId, request.Sku, request.Quantity, Price.Total(product.UnitPrice, request.Quantity), "AwaitingPayment", clock.GetUtcNow());
    await book.AddAsync(order, ct);
    return Results.Created($"/orders/{order.Id}", order);
});
app.MapGet("/orders/{id:guid}", async (Guid id, OrderBook book, CancellationToken ct) => await book.FindAsync(id, ct) is { } order ? Results.Ok(order) : Results.NotFound());
app.MapGet("/customers/{customer}/orders", (string customer, OrderBook book, CancellationToken ct) => book.OfCustomerAsync(customer, ct));
app.Run();

public sealed record PlaceOrder(string CustomerId, string Sku, int Quantity);

namespace ShopFlow.Ordering { public sealed class OrderingApp; }
