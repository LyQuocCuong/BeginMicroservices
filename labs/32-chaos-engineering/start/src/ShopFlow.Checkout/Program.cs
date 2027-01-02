using Npgsql;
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
// TODO Lab 32 (4): experiments 1, 3 and 4. No retry, no breaker, and a customer who waits ten seconds. Give this call a resilience handler:
//                  800 ms for everything, one retry, a breaker, 350 ms for one attempt. Which order? See Lab 07.
builder.Services.AddHttpClient<PaymentClient>(http =>
{
    http.BaseAddress = new(builder.Configuration["Services:Payment"] ?? "http://payment");
    http.Timeout = PaymentClient.Patience;
});

var app = builder.Build();
app.UseExceptionHandler();
app.MapGet("/health", () => "ok");

app.MapPost("/orders", async (PlaceOrder order, Prices prices, IOrderStore store, PaymentClient payment, CancellationToken ct) =>
{
    if (await prices.OfAsync(order.Product, ct) is not { } price) return Results.NotFound();
    var id = Guid.NewGuid();
    // TODO Lab 32 (4): experiments 4 and 5. What has the customer lost when the order cannot be written? Write it first, as "pending".
    //                  Then a Payment that does not answer is no reason to send the customer away: 202, and the money comes later.
    if (!await payment.ChargeAsync(id, order.Card, price, ct)) return Results.Json(new { id, status = "payment is not available" }, statusCode: StatusCodes.Status503ServiceUnavailable);
    await store.AddAsync(id, order, price, "paid", ct);
    return Results.Created($"/orders/{id}", new { id, status = "paid" });
});

app.Run();

/// <summary>For the tests: two services in one test project cannot both be called "Program".</summary>
public partial class Program;
