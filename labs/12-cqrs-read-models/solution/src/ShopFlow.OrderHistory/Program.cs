using System.Text.Json.Serialization;
using ShopFlow.ReadModels;

// Builds one generation of the read models and answers questions from the one that is LIVE.
//   dotnet run --project src/ShopFlow.OrderHistory
//   dotnet run --project src/ShopFlow.OrderHistory -- --ReadModel:Generation=v2 --urls http://localhost:5222
var builder = WebApplication.CreateBuilder(args);
if (builder.Configuration["urls"] is null) builder.WebHost.UseUrls("http://localhost:5221");
builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

var models = new ReadModelSet(builder.Configuration.GetSection("ReadModel").Get<ReadModelOptions>() ?? new ReadModelOptions());
builder.Services.AddSingleton(models);
builder.Services.AddSingleton(_ => models.KafkaAdmin());
builder.Services.AddHostedService(s => new OrderFeed(models, models.Options.Generation, s.GetRequiredService<ILogger<OrderFeed>>()));

var app = builder.Build();
app.UseDefaultFiles();
app.UseStaticFiles();       // wwwroot/index.html: three ways to live with a read model that is a moment behind

// The page may only talk to its own origin, so its order goes through here. In ShopFlow the BFF does this (Lab 06).
var shop = new HttpClient { BaseAddress = new Uri(builder.Configuration["Shop:Url"] ?? "http://localhost:5220") };
app.MapPost("/shop/orders", async (HttpRequest request, CancellationToken ct) =>
{
    using var body = new StreamContent(request.Body) { Headers = { { "Content-Type", "application/json" } } };
    using var answer = await shop.PostAsync("/orders", body, ct);
    return Results.Content(await answer.Content.ReadAsStringAsync(ct), "application/json", statusCode: (int)answer.StatusCode);
});

// The pointer is read for every request: one small query, and a switch is visible at once. Under heavy load cache it for a second.
async Task<OrderHistoryStore> LiveAsync(CancellationToken ct) => models.Store(await models.Switch.LiveAsync(ct) ?? models.Options.Generation);

// ?orderId=SO-1&version=1 = "I have just written this, show me at least that". upToDate=false means: not in time, the page should say so.
app.MapGet("/customers/{id}/orders", async (string id, string? orderId, int? version, int? take, CancellationToken ct) =>
{
    var store = await LiveAsync(ct);
    var upToDate = orderId is null || version is null || await store.WaitForAsync(orderId, version.Value, TimeSpan.FromMilliseconds(500), ct);
    var page = await store.ListAsync(new HistoryFilter(CustomerId: id), take ?? 20, ct);
    return new { upToDate, page.Total, orders = page.Orders.Select(Show) };
});

app.MapGet("/orders", async (string? paymentMethod, string? carrier, OrderStatus? status, int? take, CancellationToken ct) =>
{
    var page = await (await LiveAsync(ct)).ListAsync(new HistoryFilter(null, status, paymentMethod, carrier, HistorySort.NewestShipped), take ?? 20, ct);
    return new { page.Total, orders = page.Orders.Select(Show) };
});

app.MapGet("/support/search", (string q, int? take, CancellationToken ct) => models.Index(models.Options.Generation).SearchAsync(q, take ?? 20, ct: ct));

app.MapDelete("/customers/{id}/personal-data", (string id, CancellationToken ct) => models.Eraser.EraseAsync(id, ct));

app.MapGet("/status", async (Confluent.Kafka.IAdminClient admin, CancellationToken ct) => new
{
    live = await models.Switch.LiveAsync(ct),
    builds = models.Options.Generation,
    lag = await models.LagAsync(admin, models.Options.Generation),
    gaps = (await models.Store(models.Options.Generation).GapsAsync(5, ct)).Select(o => new { o.OrderId, o.Version, waiting = o.Pending.Select(p => p.Sequence) }),
});
app.Run();

static object Show(OrderView o) => new
{
    o.OrderId, o.Version, o.Status, o.CustomerName, o.Amount, o.PlacedAt, o.PaymentMethod, o.Carrier, o.TrackingCode, o.ShippedAt,
    lines = o.Lines.Select(l => new { l.Sku, l.Name, l.Quantity, l.Price }),
};
