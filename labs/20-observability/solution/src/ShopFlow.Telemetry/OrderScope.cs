using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace ShopFlow.Telemetry;

/// <summary>
/// "Where is order SF-7K2M9QXA?" is the question we get, so every span and every log line of an order carries its id under ONE name.
/// Never a metric: there are millions of ids, and each would be a time series.
/// </summary>
public static class OrderScope
{
    public const string OrderId = "order.id";

    public static IDisposable? BeginOrder(this ILogger logger, string orderId)
    {
        Activity.Current?.SetTag(OrderId, orderId);
        return logger.BeginScope(new KeyValuePair<string, object?>[] { new(OrderId, orderId) });
    }
}
