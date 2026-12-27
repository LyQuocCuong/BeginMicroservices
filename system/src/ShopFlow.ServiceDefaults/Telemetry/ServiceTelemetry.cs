using System.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace ShopFlow.ServiceDefaults.Telemetry;

/// <summary>Logs, metrics and traces, the same in every service (Lab 20). Where they go is not our business: OTEL_EXPORTER_OTLP_ENDPOINT says it.</summary>
public static class ServiceTelemetry
{
    /// <summary>Our own spans. Our own meters are called "ShopFlow" or "ShopFlow.Something".</summary>
    public const string SourceName = "ShopFlow";
    public static readonly ActivitySource Source = new(SourceName);

    /// <summary>
    /// The only tags our own metrics may have. Every combination of values is a time series of its own, in memory and on disk, so a new
    /// tag needs a line here and somebody who asks "how many values?". An order id is never one of them.
    /// </summary>
    private static readonly string[] MetricTags = ["result", "slo", "generation"];

    /// <summary>
    /// "Where is order 98ddb7bb-...?" is the question we get. Every service that works on an order says so on its span, under ONE name.
    /// Search for { span.order.id = "..." } in Tempo; the logs hang on the trace.
    /// </summary>
    public static void ThisIsAbout(Guid orderId) => Activity.Current?.SetTag("order.id", orderId.ToString());

    internal static void AddTelemetry(this IHostApplicationBuilder builder)
    {
        // Every line knows its trace already. Without this, ASP.NET Core adds the same ids a second time, as text.
        builder.Logging.Configure(logging => logging.ActivityTrackingOptions = ActivityTrackingOptions.None);
        builder.Logging.AddOpenTelemetry(logging =>
        {
            logging.IncludeFormattedMessage = true;
            logging.IncludeScopes = true;
        });

        var telemetry = builder.Services.AddOpenTelemetry()
            .WithMetrics(metrics => metrics
                .AddMeter(SourceName, $"{SourceName}.*", "Npgsql")
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddRuntimeInstrumentation()                          // the meter System.Runtime: thread pool, heap, GC (Lab 23)
                .AddView(instrument => instrument.Meter.Name.StartsWith(SourceName, StringComparison.Ordinal)
                    ? new MetricStreamConfiguration { TagKeys = MetricTags, CardinalityLimit = 100 }
                    : null)
                .SetExemplarFilter(ExemplarFilterType.TraceBased))    // a measurement remembers the trace it was made in
            .WithTracing(tracing => tracing
                .AddSource(SourceName, "Npgsql", "Grpc.Net.Client")   // without the last one, the call to Catalog hangs loose in the tree
                .AddAspNetCoreInstrumentation(asp => asp.Filter = http => !IsHealthProbe(http))
                .AddHttpClientInstrumentation());

        // The AppHost sets this variable; without a collector there is nothing to export to.
        if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
            telemetry.UseOtlpExporter();
    }

    internal static bool IsHealthProbe(HttpContext http) => http.Request.Path.StartsWithSegments("/health");
}
