using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.DependencyInjection;

namespace ShopFlow.Tests;

/// <summary>
/// Hears every measurement of our own meters. Make it BEFORE the service, or the zeros of the start are missed. Tests run at the same time
/// in one process, so always ask for the numbers of one service.
/// </summary>
public sealed class Measurements : IDisposable
{
    private readonly MeterListener _listener = new();
    private readonly ConcurrentQueue<(object? Factory, string Metric, Dictionary<string, object?> Tags, long Value)> _all = new();

    public Measurements()
    {
        _listener.InstrumentPublished = (instrument, listener) => { if (instrument.Meter.Name.StartsWith("ShopFlow", StringComparison.Ordinal)) listener.EnableMeasurementEvents(instrument); };
        _listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) => _all.Enqueue((instrument.Meter.Scope, instrument.Name, new(tags.ToArray()), value)));
        _listener.Start();
    }

    /// <summary>What this service has measured with this tag, oldest first. Gauges are asked now.</summary>
    public long[] Of(IServiceProvider service, string metric, params (string Tag, string Value)[] tags)
    {
        _listener.RecordObservableInstruments();
        var factory = service.GetRequiredService<IMeterFactory>();
        return [.. _all.Where(m => ReferenceEquals(m.Factory, factory) && m.Metric == metric && tags.All(t => Equals(m.Tags.GetValueOrDefault(t.Tag), t.Value))).Select(m => m.Value)];
    }

    public void Dispose() => _listener.Dispose();
}
