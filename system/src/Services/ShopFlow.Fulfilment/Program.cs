using ShopFlow.Fulfilment;
using ShopFlow.Messaging;
using ShopFlow.ServiceDefaults;
using Temporalio.Client;
using Wolverine.ErrorHandling;

// Orders in instalments: a person decides, and that can take three days (Lab 15). No database: the state lives in Temporal.
var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.AddListenOnlyMessaging("fulfilment", messaging =>
{
    messaging.SubscribeTo<OrderPlacedHandler>("shopflow.orders", queue: "fulfilment.orders", "order.placed");
    // Not the fault of the order: it waits in RabbitMQ until Temporal is back. Every other error goes to the dead-letter queue.
    messaging.Policies.OnException<TemporalAwayException>().RequeueIndefinitely();
});

var policy = builder.Configuration.GetSection("Approval").Get<ApprovalPolicy>()!;
if (policy.RemindAfter <= TimeSpan.Zero || policy.Deadline <= policy.RemindAfter)
    throw new InvalidOperationException("Approval: 0 < RemindAfter < Deadline is required");
builder.Services.AddSingleton(policy);

// Lazy: it connects with the first call, so Temporal may start after us. It is not part of "ready" either, like RabbitMQ and Kafka.
var temporal = builder.Configuration.GetConnectionString("temporal") ?? throw new InvalidOperationException(
    "ConnectionStrings:temporal is not configured. Start the system with the AppHost, or set ConnectionStrings__temporal.");
builder.Services.AddSingleton<ITemporalClient>(services => TemporalClient.CreateLazy(new(temporal)
{
    Namespace = "default", LoggerFactory = services.GetRequiredService<ILoggerFactory>(),
}));
builder.Services.AddSingleton<FulfilmentDesk>();
builder.Services.AddScoped<FulfilmentActivities>();
builder.Services.AddHostedService<FulfilmentWorker>();

// One attempt each: Temporal is the tier that retries. The bank may take three seconds.
builder.AddServiceClient<PaymentClient>("payment", call => call.AttemptTimeoutMs = 5000);
builder.AddServiceClient<OrderingClient>("ordering", call => call.AttemptTimeoutMs = 3000);

var app = builder.Build();
app.UseServiceDefaults();

// For the staff of ShopFlow. Nobody checks who is asking until Lab 16, so the gateway has no route to this service.
app.MapGet("/orders/{id:guid}", (Guid id, FulfilmentDesk desk, HttpResponse response, CancellationToken ct) => AnswerAsync(response, async () =>
    await desk.StatusAsync(id, ct) is { } status ? Results.Ok(status) : Results.NotFound()));

app.MapPost("/orders/{id:guid}/decision", (Guid id, Decision decision, FulfilmentDesk desk, HttpResponse response, CancellationToken ct) => AnswerAsync(response, async () =>
{
    if (string.IsNullOrWhiteSpace(decision.By) || decision.By.Length > 20) return Results.Problem("by is required: your staff number, not your name", statusCode: 400);
    return await desk.DecideAsync(id, decision, ct) switch
    {
        (_, { } problem) => Results.Problem(problem, statusCode: 409),
        ({ } status, _) => Results.Ok(status),
        _ => Results.NotFound(),
    };
}));

app.Run();

static async Task<IResult> AnswerAsync(HttpResponse response, Func<Task<IResult>> question)
{
    try { return await question(); }
    catch (TemporalAwayException)
    {
        response.Headers.RetryAfter = "5";
        return Results.Problem("Nobody knows yet whether your answer has arrived. Look at the order, then ask again.", statusCode: 503);
    }
}
