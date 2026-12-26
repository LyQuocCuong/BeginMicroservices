using Confluent.Kafka;
using Grpc.Core;
using ShopFlow.Contracts.Catalog.V1;
using ShopFlow.Messaging;
using ShopFlow.Ordering;
using ShopFlow.ServiceDefaults;
using Wolverine;
using Wolverine.ErrorHandling;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.AddServiceDatabase(OrderStore.Schema);
builder.AddServiceMessaging("ordering", messaging =>
{
    messaging.PublishEvent<OrderPlaced>("shopflow.orders", "order.placed");
    messaging.PublishEvent<OrderCancelled>("shopflow.orders", "order.cancelled");
    messaging.SubscribeTo<PaymentSettledHandler>("shopflow.payments", queue: "ordering.payments", "payment.settled");

    // Kafka is not a second broker of Wolverine: its transport writes "ping" messages into the topic, and our topic is kept for ever.
    // So the event waits in our own outbox tables, and a handler appends it. Kafka is away: orders go on, the events wait.
    messaging.PublishMessage<OrderChanged>().ToLocalQueue("order-log").UseDurableInbox();
    messaging.Discovery.IncludeType<OrderChangedHandler>();
    messaging.Policies.OnException<KafkaException>()
        .ScheduleRetryIndefinitely(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30)).WithFullJitter();
});
builder.AddOrderLog();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<OrderStore>();
builder.Services.AddTransient<PlaceOrder>();
builder.Services.AddTransient<SettleOrder>();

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

// For Fulfilment. NOT below /orders: the gateway forwards everything there. Asking twice is harmless; a confirmed order stays confirmed.
app.MapPost("/internal/orders/{id:guid}/cancellation", async (Guid id, Cancellation request, OrderStore orders, SettleOrder settle, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(request.Reason)) return Results.Problem("reason is required: the customer reads it", statusCode: 400);
    if (await orders.FindAsync(id, ct) is not { } order) return Results.NotFound();
    await settle.HandleAsync(order, request.Reason, ct);
    order = (await orders.FindAsync(id, ct))!;
    return order.Status == Order.Cancelled ? Results.Ok(order) : Results.Problem($"The order is {order.Status}", statusCode: 409);
});

app.Run();
