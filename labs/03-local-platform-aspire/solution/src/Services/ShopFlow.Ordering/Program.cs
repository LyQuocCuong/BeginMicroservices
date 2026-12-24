using ShopFlow.Ordering;
using ShopFlow.ServiceDefaults;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.AddServiceDatabase(OrderStore.Schema);
builder.Services.AddSingleton<OrderStore>();
builder.Services.AddTransient<PlaceOrder>();

// Names, not addresses. The short timeout is the least a caller owes itself; retries and circuit breakers: Lab 07.
builder.Services.AddHttpClient<CatalogClient>(http => { http.BaseAddress = new("http://catalog"); http.Timeout = TimeSpan.FromSeconds(2); });
builder.Services.AddHttpClient<InventoryClient>(http => { http.BaseAddress = new("http://inventory"); http.Timeout = TimeSpan.FromSeconds(2); });

var app = builder.Build();
app.UseServiceDefaults();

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
