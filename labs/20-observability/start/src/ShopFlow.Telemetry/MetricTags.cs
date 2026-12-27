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

    public static MeterProviderBuilder AllowOnlyKnownTags(this MeterProviderBuilder metrics) =>
        metrics;   // TODO Lab 20 (4): a view for the instruments of our own meter, with TagKeys and a CardinalityLimit
}
