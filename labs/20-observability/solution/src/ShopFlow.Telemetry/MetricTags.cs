using System.Diagnostics.Metrics;
using OpenTelemetry.Metrics;

namespace ShopFlow.Telemetry;

/// <summary>
/// Every combination of tag values is a time series of its own, in memory and on disk. So our metrics may only use the tags in this
/// list; any other is dropped before it leaves the service. A new tag needs a line here, and somebody who asks "how many values?".
/// </summary>
public static class MetricTags
{
    public const string PaymentMethod = "payment_method";
    public const string Result = "result";

    public static MeterProviderBuilder AllowOnlyKnownTags(this MeterProviderBuilder metrics) => metrics.AddView(instrument =>
        instrument.Meter.Name == Telemetry.SourceName
            ? new MetricStreamConfiguration { TagKeys = [PaymentMethod, Result], CardinalityLimit = 100 }
            : null);
}
