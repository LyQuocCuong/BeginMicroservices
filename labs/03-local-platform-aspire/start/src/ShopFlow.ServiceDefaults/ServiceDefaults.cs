using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpLogging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace ShopFlow.ServiceDefaults;

/// <summary>The ShopFlow service standard: two lines in Program.cs, and a service behaves like all the others.</summary>
public static class ServiceDefaultsExtensions
{
    /// <summary>"Is this PROCESS broken beyond repair?" A failure means: restart me.</summary>
    public const string LivePath = "/health/live";

    /// <summary>"Can I do my work right now?" A failure means: send no traffic, but leave me running.</summary>
    public const string ReadyPath = "/health/ready";

    /// <summary>Tag for the checks of <see cref="ReadyPath"/>: things this service OWNS (its database), never a neighbour.</summary>
    public const string ReadyTag = "ready";

    public static TBuilder AddServiceDefaults<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        builder.Services.AddHealthChecks();
        builder.Services.AddProblemDetails();

        // TODO Lab 03 (2): one structured log line per request, the same four fields in every service: method, path, status code,
        //   duration. Look at AddHttpLogging (CombineLogs = true), then silence the five default lines of "Microsoft.AspNetCore".
        //   The second half is in UseServiceDefaults below: health probes must not be logged.

        // "http://inventory" → wherever the orchestrator started the service named "inventory".
        builder.Services.AddServiceDiscovery();
        builder.Services.ConfigureHttpClientDefaults(http => http.AddServiceDiscovery());

        builder.AddTelemetry();
        return builder;
    }

    private static void AddTelemetry(this IHostApplicationBuilder builder)
    {
        builder.Logging.AddOpenTelemetry(logging =>
        {
            logging.IncludeFormattedMessage = true;
            logging.IncludeScopes = true;
        });

        var telemetry = builder.Services.AddOpenTelemetry()
            .WithMetrics(metrics => metrics
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddRuntimeInstrumentation()
                .AddMeter("Npgsql"))
            .WithTracing(tracing => tracing
                .AddSource(builder.Environment.ApplicationName, "Npgsql")
                .AddAspNetCoreInstrumentation(asp => asp.Filter = http => !IsHealthProbe(http))
                .AddHttpClientInstrumentation());

        // The Aspire AppHost sets this variable; without a collector there is nothing to export to.
        if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
            telemetry.UseOtlpExporter();
    }

    public static WebApplication UseServiceDefaults(this WebApplication app)
    {
        app.UseExceptionHandler();

        // TODO Lab 03 (1): map LivePath and ReadyPath. Two questions, two different answers:
        //   live  = "is this process broken beyond repair?"  Which checks should it run, if any?
        //   ready = "can I do my work now?"  Only the checks tagged ReadyTag.
        return app;
    }

    private static bool IsHealthProbe(HttpContext http) => http.Request.Path.StartsWithSegments("/health");
}
