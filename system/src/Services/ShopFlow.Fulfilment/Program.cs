using System.Security.Claims;
using System.Text.Json.Serialization;
using ShopFlow.Fulfilment;
using ShopFlow.Messaging;
using ShopFlow.ServiceDefaults;
using ShopFlow.ServiceDefaults.Identity;
using OpenTelemetry.Trace;
using Temporalio.Client;
using Temporalio.Extensions.OpenTelemetry;
using Wolverine.ErrorHandling;

// Orders in instalments: a person decides, and that can take three days (Lab 15). No database: the state lives in Temporal.
var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.AddServiceAuthentication("fulfilment");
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
    Interceptors = [new TracingInterceptor()],   // the trace of the order goes on after three days of waiting: Temporal keeps its id with the workflow
}));
builder.Services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddSource(
    TracingInterceptor.ClientSource.Name, TracingInterceptor.WorkflowsSource.Name, TracingInterceptor.ActivitiesSource.Name));
builder.Services.AddSingleton<FulfilmentDesk>();
builder.Services.AddScoped<FulfilmentActivities>();
builder.Services.AddHostedService<FulfilmentWorker>();

// One attempt each: Temporal is the tier that retries. The bank may take three seconds.
builder.AddServiceClient<PaymentClient>("payment", CallAs.Ourselves("payments.charge"), call => call.AttemptTimeoutMs = 5000);
builder.AddServiceClient<OrderingClient>("ordering", CallAs.Ourselves("orders.cancel"), call => call.AttemptTimeoutMs = 3000);

var app = builder.Build();
app.UseServiceDefaults();

// For the staff of ShopFlow. Both are needed: the scope (a program made for this) and the role (a person who may decide).
var instalments = app.MapGroup("/orders").RequireScope("instalments.decide").RequireUserRole("approver");
instalments.MapGet("/{id:guid}", (Guid id, FulfilmentDesk desk, HttpResponse response, CancellationToken ct) => AnswerAsync(response, async () =>
    await desk.StatusAsync(id, ct) is { } status ? Results.Ok(status) : Results.NotFound()));

// "by" is the person in the token. In the body it would only be a claim, and the answer stands in the history for good.
instalments.MapPost("/{id:guid}/decision", (Guid id, DecisionRequest request, ClaimsPrincipal user, FulfilmentDesk desk, HttpResponse response, CancellationToken ct) => AnswerAsync(response, async () =>

    await desk.DecideAsync(id, new(request.Approved, By: user.Subject()), ct) switch
    {
        (_, { } problem) => Results.Problem(problem, statusCode: 409),
        ({ } status, _) => Results.Ok(status),
        _ => Results.NotFound(),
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

/// <summary>Required: a forgotten "approved" would otherwise mean false, and cancel the order.</summary>
public sealed record DecisionRequest([property: JsonRequired] bool Approved);
