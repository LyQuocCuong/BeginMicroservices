using System.Diagnostics;
using ShopFlow.ServiceDefaults.Telemetry;
using Yarp.ReverseProxy.Model;

namespace ShopFlow.Gateway;

/// <summary>
/// The promise "a checkout gets a good answer within 1 second" is counted HERE and not in Ordering: a dead Ordering counts nothing, and
/// to its own metrics the last hour looks perfect. The gateway is the last place that is still ours on the way to the customer (Lab 21).
/// It still knows nothing about orders: a route says in appsettings.json for which promise its answers count.
/// </summary>
public static class CheckoutSli
{
    public const string Slo = "checkout";
    private const string RouteMetadata = "Slo";
    public static readonly TimeSpan FastEnough = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Was this a good answer, seen from the customer's side? "Unknown product" (422) and "sold out" (409) are good answers. An answer
    /// that comes too late is no better than none. A 429 from BEHIND us means that we were too small.
    /// </summary>
    public static bool IsGood(int status, TimeSpan duration) =>
        status < StatusCodes.Status500InternalServerError && status != StatusCodes.Status429TooManyRequests && duration <= FastEnough;

    /// <summary>
    /// Goes after the rate limiter: whoever asks more often than agreed is refused there and is not counted, neither good nor bad.
    /// Otherwise anybody with a loop could spend our error budget and wake somebody up.
    /// </summary>
    public static void UseCheckoutSli(this WebApplication app) => app.Use(async (http, next) =>
    {
        if (http.GetEndpoint()?.Metadata.GetMetadata<RouteModel>()?.Config.Metadata?.GetValueOrDefault(RouteMetadata) is not { } slo) { await next(http); return; }

        var (sli, start) = (http.RequestServices.GetRequiredService<SliCounter>(), Stopwatch.GetTimestamp());
        var status = StatusCodes.Status500InternalServerError;   // what it is when the proxy throws
        try
        {
            await next(http);
            // Gone after 200 ms: changed their mind. Gone after 10 s: had enough of us. The time tells the difference.
            status = http.RequestAborted.IsCancellationRequested ? StatusCodes.Status499ClientClosedRequest : http.Response.StatusCode;
        }
        finally { sli.Count(slo, IsGood(status, Stopwatch.GetElapsedTime(start))); }
    });
}
