using System.Diagnostics.Metrics;
using System.Text.RegularExpressions;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using ShopFlow.Telemetry;

namespace ShopFlow.Lab20.Tests;

public sealed class MetricTagsTests
{
    [Fact]
    public void A_customer_id_never_becomes_a_time_series()
    {
        var recorder = new Recorder();
        var name = $"test.{Guid.NewGuid():N}";
        using var meter = new Meter(Telemetry.Telemetry.SourceName);
        var finished = meter.CreateCounter<long>(name);
        using var provider = Sdk.CreateMeterProviderBuilder().AddMeter(Telemetry.Telemetry.SourceName).AllowOnlyKnownTags().AddReader(recorder.Reader).Build();

        for (var customer = 0; customer < 500; customer++) finished.Add(1, new("result", "Paid"), new("customer_id", $"C-{customer}"));

        provider.ForceFlush();
        var point = recorder.Points.Where(p => p.Metric == name).ShouldHaveSingleItem();
        point.Value.ShouldBe(500);
        point.Tags.Keys.ShouldBe(["result"]);
    }

    [Fact]
    public void The_dashboard_asks_only_for_metrics_that_exist()
    {
        // As Prometheus writes them: dots become underscores, then the unit, then "total" for counters.
        string[] exist = ["shopflow_orders_placed_total", "shopflow_orders_finished_total", "shopflow_orders_waiting", "shopflow_order_duration_seconds_bucket"];
        var dashboard = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "observability", "grafana", "dashboards", "orders.json"));
        Regex.Matches(dashboard, "shopflow_[a-z_]+").Select(m => m.Value).Distinct().ShouldBe(exist, ignoreOrder: true);
    }
}
