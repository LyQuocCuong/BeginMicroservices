using System.Net;
using Microsoft.Extensions.Http.Resilience;
using Polly;

namespace ShopFlow.Resilience;

/// <summary>How a service protects itself from ONE dependency. Every layer can be switched off, to measure what it is worth.</summary>
public sealed class CallProtection
{
    /// <summary>One attempt. 0 = no timeout of our own (HttpClient gives up after 100 seconds).</summary>
    public int AttemptTimeoutMs { get; set; }

    /// <summary>Tries in total, the first one included. 1 = no retry.</summary>
    public int Attempts { get; set; } = 1;

    public int RetryDelayMs { get; set; } = 100;

    /// <summary>Retries allowed per first attempt, e.g. 0.1. 0 = as many as <see cref="Attempts"/> permits.</summary>
    public double RetryBudget { get; set; }

    /// <summary>Calls in progress at the same time (bulkhead). 0 = unlimited.</summary>
    public int MaxConcurrent { get; set; }

    public bool CircuitBreaker { get; set; }
    public int BreakSeconds { get; set; } = 3;

    /// <summary>Time kept back from the budget, so that the caller can still answer the customer after the call has failed.</summary>
    public int ReserveMs { get; set; } = 200;

    public TimeSpan AttemptTimeout => AttemptTimeoutMs > 0 ? TimeSpan.FromMilliseconds(AttemptTimeoutMs) : TimeSpan.FromSeconds(100);
}

public static class CallPipeline
{
    /// <summary>Strategies run in the order they are added, the outermost first.</summary>
    public static void Configure(ResiliencePipelineBuilder<HttpResponseMessage> pipeline, CallProtection protection)
    {
        // Decide for each strategy whether it belongs outside or inside the others, and why. Add it only when its setting is on.

        // TODO Lab 07 (2): two timeouts (HttpTimeoutStrategyOptions), both only when AttemptTimeoutMs > 0.
        //   "total":   around all attempts. It changes per request, so it needs a TimeoutGenerator; TimeLeft() below knows the value.
        //   "attempt": around ONE attempt, always protection.AttemptTimeout.

        // TODO Lab 07 (3): retry when Attempts > 1. Complete Retry() below and RetryBudget.TryTakeRetry().

        // TODO Lab 07 (4): a concurrency limiter (MaxConcurrent, nobody queues) and a circuit breaker (HttpCircuitBreakerStrategyOptions):
        //   open when half of at least 10 calls within 5 seconds failed, stay open for BreakSeconds.
        //   Which of the two must see every single attempt? Which one counts a call with all its retries once?
    }

    private static HttpRetryStrategyOptions Retry(CallProtection protection)
    {
        var budget = protection.RetryBudget > 0 ? new RetryBudget(protection.RetryBudget) : null;
        var retries = protection.Attempts - 1;
        return new HttpRetryStrategyOptions
        {
            MaxRetryAttempts = retries,
            Delay = TimeSpan.FromMilliseconds(protection.RetryDelayMs),
            BackoffType = DelayBackoffType.Exponential,
            UseJitter = true,
            // TODO Lab 07 (3): retry only if ALL of this is true:
            //   the failure is transient (HttpClientResiliencePredicates), the service did not say "I am full" (IsOverloaded),
            //   there is time left for another attempt, and the retry budget gives a token.
            //   The budget must also hear about every FIRST attempt (args.AttemptNumber == 0).
            //   Take the token last, and not when this was the final attempt: a token that is taken is spent.
            ShouldHandle = _ => new(false),
        };
    }

    /// <summary>"I am full" (503 + Retry-After) is an answer, not an accident: asking again at once makes it worse.</summary>
    private static bool IsOverloaded(HttpResponseMessage? response) =>
        response is { StatusCode: HttpStatusCode.ServiceUnavailable, Headers.RetryAfter: not null };

    /// <summary>Never zero: Polly reads a timeout of zero as "no timeout".</summary>
    private static TimeSpan TimeLeft(CallProtection protection)
    {
        if (RequestBudget.Current is not { } budget) return protection.AttemptTimeout * protection.Attempts + TimeSpan.FromSeconds(1);
        var left = budget.Remaining - TimeSpan.FromMilliseconds(protection.ReserveMs);
        return left > TimeSpan.FromMilliseconds(1) ? left : TimeSpan.FromMilliseconds(1);
    }
}
