using System.Diagnostics;

namespace ShopFlow.Ordering;

/// <summary>Marks an endpoint whose answers count for an SLO. Health checks and admin pages do not.</summary>
public sealed record CountsForSlo(string Slo);

public static class CheckoutSli
{
    public static readonly TimeSpan FastEnough = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Was this a good answer, seen from the customer's side?
    /// "Your card number is too short" (400) is a good answer to a bad question. "Too many requests" (429) is not: the customer
    /// did nothing wrong, we were too small. And an answer that comes too late is no better than none.
    /// </summary>
    public static bool IsGood(int status, TimeSpan duration) =>
        status < StatusCodes.Status500InternalServerError && status != StatusCodes.Status429TooManyRequests && duration <= FastEnough;

    /// <summary>Counts each answer of the marked endpoints exactly once, also when the endpoint throws or the customer walks away.</summary>
    public static IApplicationBuilder UseCheckoutSli(this IApplicationBuilder app) => app.Use(async (http, next) =>
    {
        if (http.GetEndpoint()?.Metadata.GetMetadata<CountsForSlo>() is not { } counted) { await next(http); return; }

        var (sli, start) = (http.RequestServices.GetRequiredService<SliCounter>(), Stopwatch.GetTimestamp());
        try
        {
            await next(http);
            sli.Count(counted.Slo, IsGood(http.Response.StatusCode, Stopwatch.GetElapsedTime(start)));
        }
        catch (Exception e)
        {
            // Gone after 200 ms: changed their mind. Gone after 10 s: had enough of us. The time tells the difference.
            var status = e is OperationCanceledException && http.RequestAborted.IsCancellationRequested ? StatusCodes.Status499ClientClosedRequest : StatusCodes.Status500InternalServerError;
            sli.Count(counted.Slo, IsGood(status, Stopwatch.GetElapsedTime(start)));
            throw;
        }
    });
}
