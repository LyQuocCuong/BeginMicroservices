using ShopFlow.Ordering;
using ShopFlow.ServiceDefaults;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDatabase(OrderStore.Schema);
builder.Services.AddSingleton<OrderStore>();
builder.Services.AddTransient<PlaceOrder>();

// TODO Lab 03 (4): these addresses are true on one laptop only. Call the neighbours by NAME (http://catalog, http://inventory)
//   and let service discovery find the address. It is part of AddServiceDefaults, so do (3) first.
builder.Services.AddHttpClient<CatalogClient>(http => { http.BaseAddress = new("http://localhost:5131"); http.Timeout = TimeSpan.FromSeconds(2); });
builder.Services.AddHttpClient<InventoryClient>(http => { http.BaseAddress = new("http://localhost:5132"); http.Timeout = TimeSpan.FromSeconds(2); });

var app = builder.Build();
// TODO Lab 03 (3): "healthy" here means "everybody else is healthy too". What does an orchestrator do with that answer?
app.MapGet("/health", async (IHttpClientFactory http) =>
{
    using var client = http.CreateClient();
    await client.GetStringAsync("http://localhost:5131/healthz");
    await client.GetStringAsync("http://localhost:5132/ping");
    return "healthy";
});

app.MapPost("/orders", async (PlaceOrderRequest request, PlaceOrder placeOrder, CancellationToken ct) =>
{
    try
    {
        return await placeOrder.HandleAsync(request, ct);
    }
    // A neighbour is down or slow: THIS request fails, the service itself stays alive and ready.
    catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
    {
        return Results.Problem("A dependency is unavailable, try again later", statusCode: 503);
    }
});
app.MapGet("/orders/{id:guid}", async (Guid id, OrderStore orders, CancellationToken ct) =>
    await orders.FindAsync(id, ct) is { } order ? Results.Ok(order) : Results.NotFound());

app.Run();
