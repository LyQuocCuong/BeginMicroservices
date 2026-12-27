using System.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace ShopFlow.Telemetry;

/// <summary>One line in Program.cs, and a service tells the Collector everything: logs, metrics and traces, under one name.</summary>
public static class Telemetry
{
    /// <summary>The name of our own spans and metrics. A source that nobody has subscribed to is silent, without any warning.</summary>
    public const string SourceName = "ShopFlow";
    public static readonly ActivitySource Source = new(SourceName);

    public static void AddTelemetry(this IHostApplicationBuilder builder, string service)
    {
        // Every line knows its trace already. Without this, ASP.NET Core adds the same ids a second time, as text.
        builder.Logging.Configure(logging => logging.ActivityTrackingOptions = ActivityTrackingOptions.None);
        builder.Logging.AddOpenTelemetry(logs =>
        {
            logs.IncludeFormattedMessage = true;
            logs.IncludeScopes = true;                       // order.id comes from a scope, see OrderScope
        });
        // TODO Lab 20 (1): subscribe to everything a service has to tell, and send it to the Collector.
        //   Traces: our own source, "Npgsql", ASP.NET Core (IsWorthATrace is the filter), HttpClient, and whatever "No_span_hangs_loose" misses.
        //   Metrics: our own meter, "Npgsql", ASP.NET Core, HttpClient, the runtime; AllowOnlyKnownTags; exemplars for measurements inside a trace.
        //   One call sends all three signals: UseOtlpExporter.
        builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(service))
            .WithTracing()
            .WithMetrics();
    }

    // The fake bank lives in Payment only to keep the lab small. A real bank does not send its spans to us either.
    private static bool IsWorthATrace(HttpContext http) =>
        !http.Request.Path.StartsWithSegments("/health") && !http.Request.Path.StartsWithSegments("/fake-bank");
}
