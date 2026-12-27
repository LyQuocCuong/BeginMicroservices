using System.Diagnostics;
using System.Security.Cryptography;
using Npgsql;
using ShopFlow.Contracts.Inventory.V1;
using ShopFlow.Messaging;
using ShopFlow.Ordering;
using ShopFlow.Telemetry;

var builder = WebApplication.CreateBuilder(args);
builder.AddTelemetry("ordering");

var kafka = builder.Configuration.GetSection("Kafka").Get<KafkaSettings>() ?? new();
builder.Services.AddSingleton(kafka);
builder.Services.AddSingleton(builder.Configuration.GetSection("Orders").Get<OrderSettings>() ?? new());
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(_ =>
{
    var database = new NpgsqlDataSourceBuilder(builder.Configuration.GetConnectionString("database"));
    // The relay asks "anything new?" ten times a second. A query that belongs to no request is housekeeping, not a story to tell.
    database.ConfigureTracing(o => o
        .ConfigureCommandFilter(_ => Activity.Current is not null)
        .ConfigureBatchFilter(_ => Activity.Current is not null)
        .EnablePhysicalOpenTracing(false));
    return database.Build();
});
builder.Services.AddSingleton<OrderBook>();
builder.Services.AddSingleton<OrderMetrics>();
builder.Services.AddSingleton<Producer>();
builder.Services.AddGrpcClient<Stock.StockClient>(o => o.Address = new Uri(builder.Configuration["Inventory:Url"]!));
builder.Services.AddHostedService<TopicSetup>();
builder.Services.AddHostedService<OutboxRelay>();
builder.Services.AddHostedService<PaymentResults>();
builder.Services.AddHostedService<WaitingOrders>();

var app = builder.Build();
await app.Services.GetRequiredService<OrderBook>().CreateAsync();

string[] paymentMethods = ["card", "wallet", "gift-card"];

app.MapPost("/orders", async (PlaceOrder wanted, OrderBook orders, OrderMetrics metrics, Stock.StockClient stock, TimeProvider clock, ILogger<OrderingApp> log, CancellationToken ct) =>
{
    // Checked before it becomes a metric tag. Otherwise everybody on the internet can invent time series for us.
    if (!paymentMethods.Contains(wanted.PaymentMethod)) return Results.BadRequest(new { error = "unknown payment method" });

    var id = "SF-" + RandomNumberGenerator.GetString("23456789ABCDEFGHJKMNPQRSTUVWXYZ", 8);
    using var _ = log.BeginOrder(id);

    var reply = await stock.ReserveAsync(new ReserveRequest { OrderId = id, Sku = wanted.Sku, Quantity = wanted.Quantity }, cancellationToken: ct);
    if (!reply.Reserved)
    {
        log.LogInformation("Refused, {Sku} is sold out", wanted.Sku);
        return Results.Conflict(new { error = "sold out" });
    }

    var order = new Order(id, wanted.CustomerId, wanted.Sku, wanted.Quantity, 12.50m * wanted.Quantity, wanted.PaymentMethod, "Pending", clock.GetUtcNow());
    await orders.AddAsync(order, wanted.Email, ct);
    metrics.Placed(order.PaymentMethod);
    // The customer id is enough to find the customer. The e-mail address has no business in a log.
    log.LogInformation("Order of customer {CustomerId} placed, total {Total}", order.CustomerId, order.Total);
    return Results.Created($"/orders/{id}", order);
});

app.MapGet("/orders/{id}", async (string id, OrderBook orders, CancellationToken ct) =>
    await orders.FindAsync(id, ct) is { } order ? Results.Ok(order) : Results.NotFound());
app.MapGet("/health", () => "ok");
app.Run();

public sealed record PlaceOrder(string CustomerId, string Email, string Sku, int Quantity, string PaymentMethod);
public sealed class OrderingApp;
