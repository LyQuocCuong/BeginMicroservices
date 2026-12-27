using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpLogging;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using ShopFlow.ServiceDefaults.Identity;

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
        // A body we cannot read is the caller's mistake (400). In Development ASP.NET Core throws instead, and that became a 500.
        builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);

        // SIGTERM: take no new work, finish what is running. Five seconds less than the 30 that Kubernetes waits before it kills.
        builder.Services.Configure<HostOptions>(options => options.ShutdownTimeout = TimeSpan.FromSeconds(25));

        // One structured line per request, the same fields in every service.
        builder.Services.AddHttpLogging(options =>
        {
            options.LoggingFields = HttpLoggingFields.RequestMethod | HttpLoggingFields.RequestPath
                | HttpLoggingFields.ResponseStatusCode | HttpLoggingFields.Duration;
            options.CombineLogs = true;
        });
        // ... instead of the five lines per request that ASP.NET Core writes by default.
        builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
        builder.Logging.AddFilter("Microsoft.AspNetCore.HttpLogging", LogLevel.Information);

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
        var ownBudget = TimeSpan.FromMilliseconds(app.Configuration.GetValue("RequestBudgetMs", 5000));
        // Probes arrive every few seconds: logging them would bury everything else.
        app.UseWhen(http => !IsHealthProbe(http), branch =>
        {
            branch.UseHttpLogging();
            branch.UseRequestBudget(ownBudget);
        });
        app.UseExceptionHandler();
        if (app.Services.GetService<ServiceIdentity>() is not null)   // everybody but the gateway: see AddServiceAuthentication
        {
            app.UseAuthentication();
            app.UseAuthorization();
        }

        // Live runs NO check at all: that the process answers is the answer.
        app.MapHealthChecks(LivePath, new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
        app.MapHealthChecks(ReadyPath, new HealthCheckOptions { Predicate = check => check.Tags.Contains(ReadyTag) }).AllowAnonymous();
        return app;
    }

    private static bool IsHealthProbe(HttpContext http) => http.Request.Path.StartsWithSegments("/health");
}
