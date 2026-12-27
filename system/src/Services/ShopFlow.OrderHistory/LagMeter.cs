using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using ShopFlow.ServiceDefaults.Telemetry;

namespace ShopFlow.OrderHistory;

/// <summary>
/// The lag as a metric, for the alert. Every request can be fast and green while the history has stood still for an hour. A generation whose
/// lag is not known has no value at all: "0" would say that all is well.
/// </summary>
public sealed class LagMeter : BackgroundService
{
    public const string MetricName = "shopflow.history.lag";
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(15);
    private readonly ConcurrentDictionary<string, long> _known = new();
    private readonly OrderLogLag _lag;
    private readonly IReadOnlyList<string> _generations;

    public LagMeter(OrderLogLag lag, IReadOnlyList<string> generations, IMeterFactory meters)
    {
        (_lag, _generations) = (lag, generations);
        // The meter is asked at the pace of the exporter, and Kafka may take seconds to answer. So it only tells what we asked last.
        meters.Create($"{ServiceTelemetry.SourceName}.OrderHistory").CreateObservableGauge(MetricName,
            () => _known.Select(g => new Measurement<long>(g.Value, new KeyValuePair<string, object?>("generation", g.Key))), "{event}", "Orders events that are in Kafka and not in the read model yet");
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            foreach (var generation in _generations)
                if (await _lag.OfAsync(generation) is { } events) _known[generation] = events;
                else _known.TryRemove(generation, out _);
            await Task.Delay(Pause, stoppingToken);
        }
    }
}
