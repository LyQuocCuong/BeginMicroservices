using System.Text.Json.Serialization;
using ShopFlow.Fulfilment;
using Temporalio.Client;
using Temporalio.Extensions.Hosting;

// The API and the worker of the process.   Port 5250.
var builder = WebApplication.CreateBuilder(args);
var temporal = builder.Configuration["Temporal:Address"]!;
builder.Services.AddHttpClient<ShopClient>(http =>
{
    http.BaseAddress = new(builder.Configuration["Shop:Url"]!);
    http.Timeout = TimeSpan.FromSeconds(5);
});
builder.Services.ConfigureHttpJsonOptions(json => json.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddTemporalClient(temporal, "default");
builder.Services.AddSingleton(services => new FulfilmentDesk(services.GetRequiredService<ITemporalClient>()));
builder.Services.AddHostedTemporalWorker(FulfilmentWorkflow.TaskQueue)
    .AddScopedActivities<FulfilmentActivities>()
    .AddWorkflow<FulfilmentWorkflow>();
var app = builder.Build();

app.MapPost("/orders", async (FulfilmentOrder order, FulfilmentDesk desk) =>
{
    await desk.StartAsync(order with { Policy = order.Policy ?? FulfilmentPolicy.Standard });
    return Results.Accepted($"/orders/{order.OrderId}");
});
app.MapGet("/orders/{orderId}", (string orderId, FulfilmentDesk desk) => desk.StatusAsync(orderId));
app.MapPost("/orders/{orderId}/decision", async (string orderId, Decision decision, FulfilmentDesk desk) =>
    await desk.DecideAsync(orderId, decision) is { } problem ? Results.Problem(problem, statusCode: 409) : Results.Ok());
app.MapPost("/orders/{orderId}/cancel", async (string orderId, string reason, FulfilmentDesk desk) =>
{
    await desk.CancelAsync(orderId, reason);
    return Results.Accepted();
});
app.MapGet("/health/live", () => "ok");

await app.RunAsync();
