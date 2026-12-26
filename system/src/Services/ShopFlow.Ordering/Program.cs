using Grpc.Core;
using ShopFlow.Contracts.Catalog.V1;
using ShopFlow.Messaging;
using ShopFlow.Ordering;
using ShopFlow.ServiceDefaults;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.AddServiceDatabase(OrderStore.Schema);
builder.AddServiceMessaging("ordering", messaging =>
{
    messaging.PublishEvent<OrderPlaced>("shopflow.orders", "order.placed");
    messaging.PublishEvent<OrderCancelled>("shopflow.orders", "order.cancelled");
    messaging.SubscribeTo<PaymentSettledHandler>("shopflow.payments", queue: "ordering.payments", "payment.settled");
});
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<OrderStore>();
builder.Services.AddTransient<PlaceOrder>();

// Names, not addresses: "_grpc.catalog" is the endpoint called "grpc" of the service "catalog".
builder.Services.AddTransient<PriceClient>();
builder.Services.AddGrpcClient<CatalogPrices.CatalogPricesClient>(grpc => grpc.Address = new("http://_grpc.catalog"))
    .ConfigureChannel(channel => channel.ServiceConfig = PriceClient.Retries);
// Ordering knows that its calls can be repeated, so it is the one tier that retries.
builder.AddServiceClient<InventoryClient>("inventory", call => call.Attempts = 3);

var app = builder.Build();
app.UseServiceDefaults();

app.MapPost("/orders", async (PlaceOrderRequest request, HttpContext http, PlaceOrder placeOrder, CancellationToken ct) =>
{
    try
    {
        return await placeOrder.HandleAsync(http.Request.Headers[IdempotencyKey.Header], request, http.Response, ct);
    }
    // A neighbour is down or slow: THIS request fails, the service itself stays alive and ready.
    catch (Exception ex) when (ex.IsUnavailable(ct) || ex is MessagingNotReadyException
        or RpcException { StatusCode: StatusCode.Unavailable or StatusCode.DeadlineExceeded or StatusCode.ResourceExhausted or StatusCode.Internal })
    {
        http.Response.Headers.RetryAfter = "1";
        return Results.Problem("A dependency is unavailable. Repeat the request with the same Idempotency-Key.", statusCode: 503);
    }
});
app.MapGet("/orders/{id:guid}", async (Guid id, OrderStore orders, CancellationToken ct) =>
    await orders.FindAsync(id, ct) is { } order ? Results.Ok(order) : Results.NotFound());

app.Run();
