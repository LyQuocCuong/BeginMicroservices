using System.Diagnostics.Metrics;
using OpenTelemetry;
using OpenTelemetry.Exporter;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;

namespace ShopFlow.Drill;

/// <summary>"Which customers wait longest?" One more tag on one histogram. Three versions of the same metric, in a service of its own.</summary>
public static class Cardinality
{
    public static async Task MeasureAsync(int customers)
    {
        Console.WriteLine($"{customers:#,0} customers with one order each, histogram with 10 buckets\n");
        Console.WriteLine($"{"tags",-44} {"new series",11} {"Prometheus heap",17}");
        await ShowAsync("result", customers, metrics => { }, customer: false);
        await ShowAsync("result, customer_id (limit of the SDK: 2000)", customers, metrics => { }, customer: true);
        await ShowAsync("result, customer_id (limit raised)", customers, metrics => metrics.AddView("*", new MetricStreamConfiguration { CardinalityLimit = customers + 10 }), customer: true);
    }

    private static async Task ShowAsync(string label, int customers, Action<MeterProviderBuilder> configure, bool customer)
    {
        var name = $"drill-{Guid.NewGuid():N}"[..14];
        var heapBefore = await HeapAsync();
        using (var meter = new Meter(name))
        {
            var duration = meter.CreateHistogram("drill.order.duration", "s", advice: new InstrumentAdvice<double> { HistogramBucketBoundaries = [0.1, 0.25, 0.5, 1, 2.5, 5, 10, 30, 60, 300] });
            var builder = Sdk.CreateMeterProviderBuilder().ConfigureResource(r => r.AddService(name)).AddMeter(name);
            configure(builder);
            using var provider = builder.AddOtlpExporter((otlp, reader) =>
            {
                (otlp.Endpoint, otlp.Protocol) = (new Uri("http://localhost:22017"), OtlpExportProtocol.Grpc);
                otlp.TimeoutMilliseconds = 30_000;
                reader.PeriodicExportingMetricReaderOptions.ExportIntervalMilliseconds = 600_000;    // only the last export, at the end
            }).Build();
            for (var n = 0; n < customers; n++)
            {
                KeyValuePair<string, object?> result = new("result", "Paid");
                if (customer) duration.Record(n % 7, result, new("customer_id", $"C-{n}")); else duration.Record(n % 7, result);
            }
            if (!provider.ForceFlush(30_000)) Console.WriteLine("  (the export failed)");
        }
        var series = await StableAsync(async () => await Backends.MetricAsync($"count({{job=\"{name}\"}})") ?? 0);
        Console.WriteLine($"{label,-44} {series,11:#,0} {(await HeapAsync() - heapBefore) / 1024 / 1024,12:+0.0;-0.0} MB");
    }

    private static async Task<double> StableAsync(Func<Task<double>> ask)
    {
        for (double last = -1; ;)
        {
            await Task.Delay(3000);
            var now = await ask();
            if (now > 0 && now == last) return now;
            last = now;
        }
    }

    // What Prometheus says about itself, directly from its own page: nobody scrapes it here.
    private static async Task<double> HeapAsync()
    {
        using var http = new HttpClient();
        var lines = (await http.GetStringAsync("http://localhost:22090/metrics")).Split('\n');
        return double.Parse(lines.First(l => l.StartsWith("go_memstats_heap_inuse_bytes ", StringComparison.Ordinal)).Split(' ')[1], System.Globalization.CultureInfo.InvariantCulture);
    }
}
