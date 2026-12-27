using Microsoft.Extensions.Logging;

namespace ShopFlow.Telemetry;

/// <summary>
/// "Where is order SF-7K2M9QXA?" is the question we get, so every span and every log line of an order carries its id under ONE name.
/// Never a metric: there are millions of ids, and each would be a time series.
/// </summary>
public static class OrderScope
{
    public const string OrderId = "order.id";

    // TODO Lab 20 (5): a tag on the current span, and a scope for all log lines until the caller disposes it.
    public static IDisposable? BeginOrder(this ILogger logger, string orderId) => null;
}
