using System.Diagnostics.Metrics;
using ShopFlow.Telemetry;

namespace ShopFlow.Ordering;

/// <summary>
/// What the business wants to know, not what the server feels. CPU and HTTP errors can all be fine while no order gets finished.
/// Tags are for questions like "which payment method?": a few known values. An order id or a customer id belongs into the trace.
/// </summary>
public sealed class OrderMetrics : IDisposable
{
    private readonly Meter _meter;
    private readonly Counter<long> _placed, _finished;
    private readonly Histogram<double> _duration;
    private long _waiting = -1;

    public OrderMetrics(IMeterFactory meters)
    {
        _meter = meters.Create(Telemetry.Telemetry.SourceName);
        _placed = _meter.CreateCounter<long>("shopflow.orders.placed", "{order}", "Orders accepted from customers");
        _finished = _meter.CreateCounter<long>("shopflow.orders.finished", "{order}", "Orders that got their final answer");
        // The default buckets are made for milliseconds. Ours are seconds, around the promise "an answer within 5 s".
        _duration = _meter.CreateHistogram("shopflow.order.duration", "s", "From placed to finished", advice: new InstrumentAdvice<double>
            { HistogramBucketBoundaries = [0.1, 0.25, 0.5, 1, 2.5, 5, 10, 30, 60, 300] });
        _meter.CreateObservableGauge("shopflow.orders.waiting", () => Volatile.Read(ref _waiting) is >= 0 and var n ? [new Measurement<long>(n)] : Array.Empty<Measurement<long>>(),
            "{order}", "Orders that are pending for too long");
    }

    public void Placed(string paymentMethod) => _placed.Add(1, new KeyValuePair<string, object?>(MetricTags.PaymentMethod, paymentMethod));

    public void Finished(string result, TimeSpan duration)
    {
        var tag = new KeyValuePair<string, object?>(MetricTags.Result, result);
        _finished.Add(1, tag);
        _duration.Record(duration.TotalSeconds, tag);
    }

    public void Waiting(long orders) => Volatile.Write(ref _waiting, orders);

    public void Dispose() => _meter.Dispose();
}
