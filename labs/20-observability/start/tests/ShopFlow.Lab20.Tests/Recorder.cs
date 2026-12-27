using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace ShopFlow.Lab20.Tests;

public sealed record Line(string? Trace, LogLevel Level, string Text, IReadOnlyDictionary<string, object?> Tags);
public sealed record Point(string Metric, IReadOnlyDictionary<string, object?> Tags, double Value, IReadOnlyList<string> ExemplarTraces, IReadOnlyList<double> Buckets);

/// <summary>Takes the place of the Collector: it keeps what a service would have sent.</summary>
public sealed class Recorder
{
    private readonly ConcurrentQueue<Activity> _spans = new();
    private readonly ConcurrentQueue<Line> _lines = new();
    private volatile IReadOnlyList<Point> _points = [];

    /// <summary>All spans of the PROCESS: other tests run at the same time, so always ask for one trace.</summary>
    public IReadOnlyList<Activity> Trace(string trace) => [.. _spans.Where(s => s.TraceId.ToHexString() == trace)];
    public IReadOnlyList<Activity> Spans => [.. _spans];
    public IReadOnlyList<Line> Lines => [.. _lines];
    public IReadOnlyList<Point> Points => _points;

    public void ListenTo(IServiceCollection services) => services
        .ConfigureOpenTelemetryTracerProvider(traces => traces.AddProcessor(SpanProcessor))
        .ConfigureOpenTelemetryLoggerProvider(logs => logs.AddProcessor(new SimpleLogRecordExportProcessor(new Sink<LogRecord>(l => _lines.Enqueue(Read(l))))))
        .ConfigureOpenTelemetryMeterProvider(metrics => metrics.AddReader(Reader));

    public BaseProcessor<Activity> SpanProcessor => new SimpleActivityExportProcessor(new Sink<Activity>(_spans.Enqueue));

    public MetricReader Reader
    {
        get
        {
            List<Point> next = [];
            return new BaseExportingMetricReader(new Sink<Metric>(metric => next.AddRange(Read(metric)), () => (_points, next) = (next, [])));
        }
    }

    private static Line Read(LogRecord log)
    {
        var tags = new Dictionary<string, object?>();
        foreach (var tag in log.Attributes ?? []) tags[tag.Key] = tag.Value;
        log.ForEachScope((scope, all) => { foreach (var tag in scope) all[tag.Key] = tag.Value; }, tags);
        if (log.Exception is { } error) tags["exception"] = error.ToString();
        return new(log.TraceId == default ? null : log.TraceId.ToHexString(), log.LogLevel, log.FormattedMessage ?? log.Body ?? "", tags);
    }

    private static IEnumerable<Point> Read(Metric metric)
    {
        List<Point> points = [];
        foreach (ref readonly var point in metric.GetMetricPoints())
        {
            var tags = new Dictionary<string, object?>();
            foreach (var tag in point.Tags) tags[tag.Key] = tag.Value;
            List<string> traces = [];
            if (point.TryGetExemplars(out var exemplars)) foreach (ref readonly var one in exemplars) traces.Add(one.TraceId.ToHexString());
            List<double> buckets = [];
            if (metric.MetricType == MetricType.Histogram) foreach (var bucket in point.GetHistogramBuckets()) buckets.Add(bucket.ExplicitBound);
            var value = metric.MetricType switch
            {
                MetricType.LongSum => point.GetSumLong(), MetricType.LongGauge => point.GetGaugeLastValueLong(),
                MetricType.Histogram => point.GetHistogramCount(), _ => double.NaN,
            };
            points.Add(new(metric.Name, tags, value, traces, buckets));
        }
        return points;
    }

    private sealed class Sink<T>(Action<T> take, Action? done = null) : BaseExporter<T> where T : class
    {
        public override ExportResult Export(in Batch<T> batch)
        {
            foreach (var one in batch) take(one);
            done?.Invoke();
            return ExportResult.Success;
        }
    }
}
