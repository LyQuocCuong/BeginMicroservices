using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace ShopFlow.ServiceDefaults;

/// <summary>
/// The time that is left for ONE customer request, over all services it passes through (Lab 07).
/// The gateway starts it; every call downstream carries what remains.
/// </summary>
public sealed class RequestBudget
{
    /// <summary>Milliseconds that REMAIN. A duration, not a clock time: the clocks of two servers never agree.</summary>
    public const string Header = "X-Budget-Ms";

    private static readonly AsyncLocal<RequestBudget?> Ambient = new();
    private readonly long _started = TimeProvider.System.GetTimestamp();
    private readonly TimeSpan _total;

    private RequestBudget(TimeSpan total) => _total = total;

    /// <summary>The budget of the request being handled. Null in a message handler: nobody is waiting there.</summary>
    public static RequestBudget? Current => Ambient.Value;

    public TimeSpan Remaining =>
        _total - TimeProvider.System.GetElapsedTime(_started) is var left && left > TimeSpan.Zero ? left : TimeSpan.Zero;

    /// <summary>The caller's remaining time, but never more than this service grants itself.</summary>
    public static RequestBudget Start(string? header, TimeSpan ownMaximum) =>
        Ambient.Value = new RequestBudget(long.TryParse(header, out var ms) && ms >= 0 && ms < ownMaximum.TotalMilliseconds
            ? TimeSpan.FromMilliseconds(ms)
            : ownMaximum);

    /// <summary>For one attempt: nobody listens after its own limit, nor after the budget is spent.</summary>
    public static TimeSpan ForAttempt(TimeSpan attemptTimeout) =>
        Current is { } budget && budget.Remaining < attemptTimeout ? budget.Remaining : attemptTimeout;

    public static string ToHeader(TimeSpan time) => ((long)time.TotalMilliseconds).ToString();
}

/// <summary>Writes the remaining budget on every attempt. It sits INSIDE the retry, so a second attempt sends a smaller number.</summary>
internal sealed class BudgetHandler(TimeSpan attemptTimeout) : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        request.Headers.Remove(RequestBudget.Header);
        request.Headers.Add(RequestBudget.Header, RequestBudget.ToHeader(RequestBudget.ForAttempt(attemptTimeout)));
        return base.SendAsync(request, ct);
    }
}

internal static class RequestBudgetMiddleware
{
    /// <summary>Cancels <c>HttpContext.RequestAborted</c> when the budget is spent: every handler that passes its token on stops by itself.</summary>
    public static void UseRequestBudget(this IApplicationBuilder app, TimeSpan ownMaximum) => app.Use(async (http, next) =>
    {
        var budget = RequestBudget.Start(http.Request.Headers[RequestBudget.Header], ownMaximum);
        using var spent = new CancellationTokenSource(budget.Remaining);
        using var either = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted, spent.Token);
        http.RequestAborted = either.Token;

        await next(http);   // the exception handler is further inside: a cancelled request comes back as a status code

        if (spent.IsCancellationRequested && !http.Response.HasStarted && http.Response.StatusCode >= 400)
            http.Response.StatusCode = StatusCodes.Status504GatewayTimeout;
    });
}
