using System.Security.Claims;
using Confluent.Kafka;
using Grpc.Core;
using ShopFlow.Contracts.Catalog.V1;
using ShopFlow.Messaging;
using ShopFlow.Ordering;
using ShopFlow.ServiceDefaults;
using ShopFlow.ServiceDefaults.Identity;
using ShopFlow.ServiceDefaults.Telemetry;
using Wolverine;
using Wolverine.ErrorHandling;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.AddServiceAuthentication("ordering");
builder.AddServiceDatabase(OrderStore.Schema + Checkouts.Schema);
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
        // The last pause is also how long an order may be missing from "my orders" after Kafka is back, and the jitter can double it.
        .ScheduleRetryIndefinitely(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10)).WithFullJitter();
});
builder.AddOrderLog();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<OrderStore>();
builder.Services.AddSingleton<Checkouts>();
builder.Services.AddTransient<PlaceOrder>();
builder.Services.AddTransient<SettleOrder>();
builder.Services.AddSli(ConfirmationJudge.Slo);
builder.Services.AddSingleton<ConfirmationJudge>().AddHostedService(services => services.GetRequiredService<ConfirmationJudge>());

// Names, not addresses: "_grpc.catalog" is the endpoint called "grpc" of the service "catalog".
builder.Services.AddTransient<PriceClient>();
builder.Services.AddGrpcClient<CatalogPrices.CatalogPricesClient>(grpc => grpc.Address = new("http://_grpc.catalog"))
    .ConfigureChannel(channel => channel.ServiceConfig = PriceClient.Retries);
// Ordering knows that its calls can be repeated, so it is the one tier that retries. Inventory does not care who the customer is.
builder.AddServiceClient<InventoryClient>("inventory", CallAs.Ourselves("stock.reserve"), call => call.Attempts = 3);
builder.Services.AddSingleton<AbandonedCheckouts>().AddHostedService(services => services.GetRequiredService<AbandonedCheckouts>());

// An order for a product that does not exist: it goes through our database and to Catalog, and ends there with "no".
builder.AddWarmUp(async (services, ct) => await services.GetRequiredService<PlaceOrder>().HandleAsync(
    "warm-up", Guid.NewGuid().ToString(), new([new("warm-up", 1)]), new DefaultHttpContext().Response, ct));
builder.AddWarmUp((services, ct) => services.GetRequiredService<TokenClient>().AsMyselfAsync("stock.reserve", ct));

var app = builder.Build();
app.UseServiceDefaults();

app.MapPost("/orders", async (PlaceOrderRequest request, HttpContext http, PlaceOrder placeOrder, CancellationToken ct) =>
{
    try
    {
        return await placeOrder.HandleAsync(http.User.Subject(), http.Request.Headers[IdempotencyKey.Header], request, http.Response, ct);
    }
    // A neighbour is down or slow: THIS request fails, the service itself stays alive and ready.
    catch (Exception ex) when (ex.IsUnavailable(ct) || ex is MessagingNotReadyException
        or RpcException { StatusCode: StatusCode.Unavailable or StatusCode.DeadlineExceeded or StatusCode.ResourceExhausted or StatusCode.Internal })
    {
        http.Response.Headers.RetryAfter = "1";
        return Results.Problem("A dependency is unavailable. Repeat the request with the same Idempotency-Key.", statusCode: 503);
    }
}).RequireScope("orders.write");

// Somebody else's order is "not found", not "forbidden": the answer must not tell that the order exists.
app.MapGet("/orders/{id:guid}", async (Guid id, ClaimsPrincipal user, OrderStore orders, CancellationToken ct) =>
    await orders.FindAsync(id, ct) is { } order && order.CustomerId == user.Subject() ? Results.Ok(order) : Results.NotFound())
    .RequireScope("orders.read");

// For Fulfilment, which works on its own account here. NOT below /orders: the gateway forwards everything there. Asking twice is harmless; a confirmed order stays confirmed.
app.MapPost("/internal/orders/{id:guid}/cancellation", async (Guid id, Cancellation request, OrderStore orders, SettleOrder settle, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(request.Reason)) return Results.Problem("reason is required: the customer reads it", statusCode: 400);
    if (await orders.FindAsync(id, ct) is not { } order) return Results.NotFound();
    await settle.HandleAsync(order, request.Reason, ct);
    order = (await orders.FindAsync(id, ct))!;
    return order.Status == Order.Cancelled ? Results.Ok(order) : Results.Problem($"The order is {order.Status}", statusCode: 409);
}).RequireScope("orders.cancel");

app.Run();
