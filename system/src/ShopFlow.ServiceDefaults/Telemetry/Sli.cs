using System.Diagnostics.Metrics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace ShopFlow.ServiceDefaults.Telemetry;

/// <summary>
/// Counts the events of our promises to the customer: how many there were, and how many of them were good (Lab 21). The promises
/// themselves (99.9%, 99%) and the alerts are in observability/rules/slo.yml.
/// </summary>
public sealed class SliCounter(IMeterFactory meters)
{
    public const string MetricName = "shopflow.sli.events";
    private readonly Counter<long> _events = meters.Create(ServiceTelemetry.SourceName).CreateCounter<long>(MetricName, "{event}", "Events that count for a promise, by result");

    public void Count(string slo, bool good, long events = 1) => _events.Add(events, new("slo", slo), new("result", good ? "good" : "bad"));
}

public static class SliExtensions
{
    /// <summary>This service is the one that counts for this promise.</summary>
    public static void AddSli(this IServiceCollection services, string slo)
    {
        services.AddSingleton<SliCounter>();
        services.AddSingleton<IHostedService>(provider => new Zeros(provider.GetRequiredService<SliCounter>(), slo));
    }

    /// <summary>
    /// Prometheus sees growth only between two values. A series that is born with the value 50 has not grown, and the first 50 errors
    /// would be invisible. So both series must be there with a zero, long before the first error. A hosted service, because
    /// OpenTelemetry is one, too, and was added first: a counter that nobody listens to yet forgets its zero.
    /// </summary>
    private sealed class Zeros(SliCounter sli, string slo) : IHostedService
    {
        public Task StartAsync(CancellationToken ct)
        {
            sli.Count(slo, good: true, 0);
            sli.Count(slo, good: false, 0);
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken ct) => Task.CompletedTask;
    }
}
