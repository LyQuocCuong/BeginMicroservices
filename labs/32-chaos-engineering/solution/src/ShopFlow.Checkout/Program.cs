using Microsoft.Extensions.Http.Resilience;
using Npgsql;
using Polly;
using ShopFlow.Checkout;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddProblemDetails();
builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(builder.Configuration.GetConnectionString("orders") ?? throw new InvalidOperationException("ConnectionStrings:orders is missing")));
builder.Services.AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect((builder.Configuration.GetConnectionString("redis") ?? "redis") + ",abortConnect=false"));
builder.Services.AddSingleton<IPriceCache, RedisPrices>();
builder.Services.AddSingleton<IOrderStore, PostgresOrders>();
builder.Services.AddSingleton<Prices>();
builder.Services.AddHostedService<CreateTables>();
builder.Services.AddHostedService<CollectLater>();
builder.Services.AddHttpClient<PaymentClient>(http => http.BaseAddress = new(builder.Configuration["Services:Payment"] ?? "http://payment"))
    .AddResilienceHandler("payment", pipeline => pipeline
        .AddTimeout(PaymentClient.Patience)
        .AddRetry(new HttpRetryStrategyOptions { MaxRetryAttempts = 1, Delay = TimeSpan.FromMilliseconds(20) })
        .AddCircuitBreaker(new HttpCircuitBreakerStrategyOptions { FailureRatio = 0.5, MinimumThroughput = 20, SamplingDuration = TimeSpan.FromSeconds(1), BreakDuration = TimeSpan.FromSeconds(2) })
        .AddTimeout(TimeSpan.FromMilliseconds(350)));

var app = builder.Build();
app.UseExceptionHandler();
app.MapGet("/health", () => "ok");

app.MapPost("/orders", async (PlaceOrder order, Prices prices, IOrderStore store, PaymentClient payment, CancellationToken ct) =>
{
    if (await prices.OfAsync(order.Product, ct) is not { } price) return Results.NotFound();
    var id = Guid.NewGuid();
    // First the order, then the money. If the order cannot be written, nobody has paid for nothing.
    await store.AddAsync(id, order, price, "pending", ct);
    if (!await payment.ChargeAsync(id, order.Card, price, ct)) return Results.Accepted($"/orders/{id}", new { id, status = "accepted, we collect the money later" });
    await store.PaidAsync(id, ct);
    return Results.Created($"/orders/{id}", new { id, status = "paid" });
});

app.Run();

/// <summary>For the tests: two services in one test project cannot both be called "Program".</summary>
public partial class Program;
