using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace ShopFlow.Resilience;

/// <summary>
/// The time that is left for ONE customer request, over all services it passes through.
/// The first service sets it; every call downstream carries what remains.
/// </summary>
public sealed class RequestBudget
{
    /// <summary>Milliseconds that REMAIN. A duration, not a clock time: the clocks of two servers never agree.</summary>
    public const string Header = "X-Budget-Ms";

    private static readonly AsyncLocal<RequestBudget?> Ambient = new();

    private readonly TimeProvider _time;
    private readonly long _started;
    private readonly TimeSpan _total;

    private RequestBudget(TimeSpan total, TimeProvider time) => (_total, _time, _started) = (total, time, time.GetTimestamp());

    /// <summary>The budget of the request that is being handled, or null when nobody set one.</summary>
    public static RequestBudget? Current => Ambient.Value;

    public TimeSpan Remaining
    {
        get
        {
            var left = _total - _time.GetElapsedTime(_started);
            return left > TimeSpan.Zero ? left : TimeSpan.Zero;
        }
    }

    public static RequestBudget Start(TimeSpan total, TimeProvider? time = null) =>
        Ambient.Value = new RequestBudget(total, time ?? TimeProvider.System);

    /// <summary>What a service grants itself: the caller's remaining time, but never more than its own maximum.</summary>
    public static TimeSpan Accept(string? header, TimeSpan ownMaximum) =>
        // TODO Lab 07 (1): read the caller's remaining milliseconds from the header and grant the SMALLER of the two limits.
        //   No header, or something that is not a number: our own maximum. A negative number: no time at all.
        ownMaximum;   // today: every service starts its own clock, however long the customer has been waiting

    /// <summary>The header for one attempt. Written by <see cref="BudgetHandler"/>.</summary>
    public string ForAttempt(TimeSpan attemptTimeout) =>
        // TODO Lab 07 (1): after which moment does nobody listen any more? There are two limits here as well.
        ((long)attemptTimeout.TotalMilliseconds).ToString();
}

/// <summary>Writes the remaining budget on every attempt. Registered INSIDE the resilience handler, so a retry sends a smaller number.</summary>
public sealed class BudgetHandler(TimeSpan attemptTimeout) : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        request.Headers.Remove(RequestBudget.Header);
        if (RequestBudget.Current is { } budget) request.Headers.Add(RequestBudget.Header, budget.ForAttempt(attemptTimeout));
        return base.SendAsync(request, ct);
    }
}

public static class RequestBudgetExtensions
{
    /// <summary>
    /// Starts the budget of each request and cancels <c>HttpContext.RequestAborted</c> when it is spent, so that every
    /// handler that passes its CancellationToken on stops by itself. Zero switches it off.
    /// </summary>
    public static IApplicationBuilder UseRequestBudget(this IApplicationBuilder app, TimeSpan ownMaximum)
    {
        if (ownMaximum <= TimeSpan.Zero) return app;
        var time = app.ApplicationServices.GetService<TimeProvider>() ?? TimeProvider.System;

        return app.Use(async (http, next) =>
        {
            var budget = RequestBudget.Start(RequestBudget.Accept(http.Request.Headers[RequestBudget.Header], ownMaximum), time);
            using var spent = new CancellationTokenSource(budget.Remaining, time);
            using var either = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted, spent.Token);
            http.RequestAborted = either.Token;
            try
            {
                await next(http);
            }
            catch (OperationCanceledException) when (spent.IsCancellationRequested && !http.Response.HasStarted)
            {
                http.Response.StatusCode = StatusCodes.Status504GatewayTimeout;
            }
        });
    }
}
