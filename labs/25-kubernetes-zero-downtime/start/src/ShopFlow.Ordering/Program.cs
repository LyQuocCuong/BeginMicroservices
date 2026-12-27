using ShopFlow.Ordering;

var builder = WebApplication.CreateSlimBuilder(args);
var options = builder.Configuration.Get<ShopOptions>() ?? new();
builder.Services.AddSingleton(options);
builder.Services.AddSingleton<PriceList>();
builder.Services.AddHostedService<PriceListLoader>();
// TODO Lab 25 (1): Kubernetes asks two different questions, and this answers neither: "May I send customers?" and "Must I restart you?"
builder.Services.AddHealthChecks();
builder.Services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(options.ShutdownSeconds));

var app = builder.Build();
app.MapHealthChecks("/health");

app.MapPost("/orders", async (PriceList prices) =>
{
    // The pod got a customer before it was ready.
    if (!prices.IsLoaded) return Results.Problem("The price list is not loaded yet.", statusCode: StatusCodes.Status500InternalServerError);
    // The payment provider needs between 0.3 and 1.5 seconds.
    await Task.Delay(Random.Shared.Next(300, 1500));
    return Results.Created($"/orders/{Guid.NewGuid()}", new { pod = Environment.MachineName, options.Release });
});
app.MapGet("/release", () => new { pod = Environment.MachineName, options.Release });

app.Run();

public partial class Program;
