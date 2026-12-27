using System.Security.Claims;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using MongoDB.Bson;
using MongoDB.Driver;
using ShopFlow.OrderHistory;
using ShopFlow.ServiceDefaults;
using ShopFlow.ServiceDefaults.Identity;

// The read model of the page "my orders" (Lab 12). It owns no truth: everything in its MongoDB can be deleted and built again from Kafka.
var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.AddServiceAuthentication("order-history");

var settings = builder.Configuration.GetSection("ReadModel").Get<ReadModelSettings>() ?? new ReadModelSettings();
var kafka = Required("kafka");
var url = new MongoUrl(Required("database"));
var client = MongoClientSettings.FromUrl(url);
client.ServerSelectionTimeout = TimeSpan.FromSeconds(1);   // the default is 30: a customer does not wait that long for "no"
client.SocketTimeout = TimeSpan.FromSeconds(10);           // the default is "for ever": a frozen server would freeze the consumer too
var database = new MongoClient(client).GetDatabase(url.DatabaseName ?? "order-history");
OrderHistoryStore StoreOf(string generation) => new(database, generation);

var shown = StoreOf(settings.Show);
var lag = new OrderLogLag(kafka, settings.Topic);
foreach (var generation in settings.Generations)
    builder.Services.AddSingleton<IHostedService>(services =>
        new OrderFeed(kafka, settings.Topic, generation, StoreOf(generation), services.GetRequiredService<ILogger<OrderFeed>>()));

builder.Services.AddHostedService(services => new LagMeter(lag, settings.Generations, services.GetRequiredService<System.Diagnostics.Metrics.IMeterFactory>()));

// Only MongoDB decides about "ready". Without Kafka the page is a little old, and that is much better than no page.
builder.Services.AddHealthChecks().AddAsyncCheck("database", async ct =>
{
    try { await database.RunCommandAsync<BsonDocument>(new BsonDocument("ping", 1), cancellationToken: ct); return HealthCheckResult.Healthy(); }
    catch (Exception e) when (e is MongoException or TimeoutException) { return HealthCheckResult.Unhealthy("MongoDB does not answer", e); }
}, tags: [ServiceDefaultsExtensions.ReadyTag], timeout: TimeSpan.FromSeconds(2));

var app = builder.Build();
app.UseServiceDefaults();

// ?orderId=...&version=1 means "I have just placed this order, show me at least that". behind = true: it is not here yet, the page should say so.
// Whose orders: those of the person in the token. There is no parameter for it, so nobody can ask for somebody else's.
app.MapGet("/my/orders", async (ClaimsPrincipal user, Guid? orderId, int? version, int? take, HttpResponse response, CancellationToken ct) =>
{
    try
    {
        var behind = orderId is { } id && !await shown.WaitForAsync(id, version ?? 1, settings.MaxWait, ct);
        var orders = await shown.ListAsync(user.Subject(), Math.Clamp(take ?? 20, 1, 100), ct);
        return Results.Ok(new { behind, orders });
    }
    catch (Exception e) when (e is MongoException or TimeoutException)
    {
        response.Headers.RetryAfter = "5";
        return Results.Problem("The order history is not available right now.", statusCode: 503);
    }
}).RequireScope("history.read");

// For us, not for customers. lag = null: Kafka does not answer.
app.MapGet("/status", async (CancellationToken ct) => new
{
    shows = settings.Show,
    generations = await Task.WhenAll(settings.Generations.Select(async generation => new
    {
        name = generation,
        lag = await lag.OfAsync(generation),
        orders = await StoreOf(generation).CountAsync(ct),
        unreadable = await StoreOf(generation).CountUnreadableAsync(ct),
    })),
}).RequireScope("support.read").RequireUserRole("support");

app.Run();

string Required(string name) => builder.Configuration.GetConnectionString(name)
    ?? throw new InvalidOperationException($"ConnectionStrings:{name} is not configured. Start the system with the AppHost, or set ConnectionStrings__{name}.");
