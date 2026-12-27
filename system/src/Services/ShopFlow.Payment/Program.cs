using Polly;
using Polly.CircuitBreaker;
using ShopFlow.Messaging;
using ShopFlow.Payment;
using ShopFlow.ServiceDefaults;
using ShopFlow.ServiceDefaults.Identity;
using Wolverine.ErrorHandling;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.AddServiceAuthentication("payment");
builder.AddServiceDatabase(PaymentStore.Schema);
builder.AddServiceMessaging("payment", messaging =>
{
    messaging.PublishEvent<PaymentSettled>("shopflow.payments", "payment.settled");
    messaging.SubscribeTo<OrderPlacedHandler>("shopflow.orders", queue: "payment.orders", "order.placed");

    // The bank is down, slow or full. That is not the fault of the order: keep trying until it is settled, the order stays
    // Pending meanwhile. Every other error goes to the dead-letter queue after a few tries.
    // Jitter, because all waiting orders would otherwise come back in the same second and open the breaker again.
    messaging.Policies.OnException<BrokenCircuitException>()   // nobody asked the bank: look again soon
        .ScheduleRetryIndefinitely(TimeSpan.FromSeconds(5)).WithFullJitter();
    messaging.Policies.OnException<CardProviderException>().Or<ExecutionRejectedException>()
        .ScheduleRetryIndefinitely(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30)).WithFullJitter();
});
builder.Services.Configure<CardProviderOptions>(builder.Configuration.GetSection("CardProvider"));
builder.Services.AddSingleton<ICardProvider, SimulatedCardProvider>();
builder.Services.AddSingleton<CardGate>();
builder.Services.AddSingleton<PaymentStore>();
builder.Services.AddTransient<ChargeOrder>();

var app = builder.Build();
app.UseServiceDefaults();

app.MapGet("/payments/{orderId:guid}", async (Guid orderId, PaymentStore payments, CancellationToken ct) =>
    await payments.FindAsync(orderId, ct) is { } payment ? Results.Ok(payment) : Results.NotFound())
    .RequireScope("support.read").RequireUserRole("support");

// For Fulfilment: the down payment of an order. PUT, because asking twice is the same as asking once: the first amount counts.
// "Declined" is an answer (200), not an error. The result is also announced as payment.settled, like every other payment.
app.MapPut("/payments/{orderId:guid}", async (Guid orderId, ChargeRequest request, ChargeOrder charge, HttpContext http, CancellationToken ct) =>
{
    if (request.Amount <= 0) return Results.Problem("amount must be more than 0", statusCode: 400);
    try { return Results.Ok(await charge.HandleAsync(orderId, request.Amount, ct)); }
    catch (Exception ex) when (ex is CardProviderException or ExecutionRejectedException or MessagingNotReadyException)
    {
        http.Response.Headers.RetryAfter = "5";
        return Results.Problem("Nobody knows yet whether the bank has charged. Ask again: the bank charges once per order.", statusCode: 503);
    }
}).RequireScope("payments.charge");

app.Run();
