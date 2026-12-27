using OpenTelemetry;
using OpenTelemetry.Exporter;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using ShopFlow.Ordering;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddNpgsqlDataSource(builder.Configuration.GetConnectionString("database")!);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<SliCounter>().AddSingleton<OrderBook>().AddSingleton<ConfirmationJudge>().AddSingleton<Faults>();
builder.Services.AddHostedService<Workers>();
builder.Services.AddProblemDetails();
builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource.AddService("ordering"))
    .WithMetrics(metrics => metrics.AddMeter(SliCounter.MeterName).AddOtlpExporter((exporter, reader) =>
    {
        exporter.Protocol = OtlpExportProtocol.HttpProtobuf;
        exporter.Endpoint = new Uri(builder.Configuration["Prometheus:Url"] + "/api/v1/otlp/v1/metrics");
        reader.PeriodicExportingMetricReaderOptions.ExportIntervalMilliseconds = 5000;
    }));

var app = builder.Build();
app.UseExceptionHandler();
app.UseRouting();
app.UseCheckoutSli();                                     // inside the exception handler, after routing: it must know the endpoint

app.MapPost("/checkout", async (PlaceOrder order, OrderBook book, Faults faults, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(order.Sku) || order.Quantity < 1) return Results.Problem("Which product, and how many?", statusCode: 400);
    await faults.HurtAsync(ct);
    return Results.Accepted(value: new { id = await book.PlaceAsync(order, ct) });
}).WithMetadata(new CountsForSlo("checkout"));

app.MapPut("/faults", (Faults.Setting setting, Faults faults) => faults.Now = setting);
app.MapGet("/health", () => "ok");

await app.Services.GetRequiredService<OrderBook>().CreateTableAsync();
// First somebody who listens, then the zeros. The other way round they are gone: a counter without a listener forgets at once.
app.Services.GetRequiredService<MeterProvider>();
app.Services.GetRequiredService<SliCounter>();
await app.RunAsync();

public partial class OrderingApp;
