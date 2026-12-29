using Microsoft.Extensions.Options;
using OpenFeature;
using OpenTelemetry.Exporter;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using ShopFlow.Checkout;

var builder = WebApplication.CreateBuilder(args);
builder.Services.Configure<Release>(builder.Configuration.GetSection("Release"));
builder.Services.AddSingleton<Payments>().AddSingleton<Bank>().AddSingleton<Flags>();
builder.Services.AddSingleton<IFeatureClient>(_ => Api.Instance.GetClient("checkout"));
builder.Services.AddHostedService<ConnectToFlagd>();
builder.Services.AddProblemDetails();
if (builder.Configuration["Prometheus:Url"] is { Length: > 0 } prometheus)
    builder.Services.AddOpenTelemetry()
        // Kubernetes adds two more labels, "release" and "pod_hash", with OTEL_RESOURCE_ATTRIBUTES. See k8s/checkout.yaml.
        .ConfigureResource(resource => resource.AddService("checkout", serviceInstanceId: Environment.MachineName))
        .WithMetrics(metrics => metrics.AddMeter("Microsoft.AspNetCore.Hosting", Payments.MeterName).AddOtlpExporter((exporter, reader) =>
        {
            exporter.Protocol = OtlpExportProtocol.HttpProtobuf;
            exporter.Endpoint = new Uri(prometheus + "/api/v1/otlp/v1/metrics");
            reader.PeriodicExportingMetricReaderOptions.ExportIntervalMilliseconds = 5000;
        }));

var app = builder.Build();
app.UseExceptionHandler();
app.Use((context, next) =>
{
    // At the last moment, because the exception handler throws away all headers that are already there.
    context.Response.OnStarting(() =>
    {
        context.Response.Headers["X-Release"] = context.RequestServices.GetRequiredService<IOptions<Release>>().Value.Name;
        return Task.CompletedTask;
    });
    return next();
});
app.UseRouting();

app.MapPost("/checkout", async (Order order, IOptions<Release> release, Flags flags, Payments payments, Bank bank, CancellationToken ct) =>
{
    if (release.Value.Crashes && Random.Shared.NextDouble() < 0.05) throw new NullReferenceException("order.Voucher");

    var useNew = release.Value.ReplacesCardCheck || await flags.UseNewCardCheckAsync(order.Customer, ct);
    var cardCheck = useNew ? "new" : "current";
    string? reason = null;
    if (!(useNew ? CardCheck.New(order.Card) : CardCheck.Current(order.Card))) reason = "card";
    else if (!await bank.ChargeAsync(order.Card, order.Amount, ct)) reason = "bank";

    payments.Count(reason is null ? "paid" : "refused", cardCheck);
    return Results.Ok(new { status = reason is null ? "paid" : "refused", reason, cardCheck });
});

// For support: "why does this customer see something else than I do?"
app.MapGet("/customers/{customer}/card-check", async (string customer, IOptions<Release> release, Flags flags, CancellationToken ct) =>
    release.Value.ReplacesCardCheck || await flags.UseNewCardCheckAsync(customer, ct) ? "new" : "current");
app.MapGet("/health", () => "ok");

app.Services.GetService<MeterProvider>();                 // first somebody who listens, then the zeros of the counter (Lab 21)
app.Services.GetRequiredService<Payments>();
await app.RunAsync();

public sealed record Order(string Customer, string Card, decimal Amount);
public partial class CheckoutApp;
