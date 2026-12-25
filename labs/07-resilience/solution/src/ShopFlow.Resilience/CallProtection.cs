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
        // Bulkhead: outermost, one permit covers the call with all its retries. No queue: a waiting room would hide the problem.
        if (protection.MaxConcurrent > 0) pipeline.AddConcurrencyLimiter(protection.MaxConcurrent, queueLimit: 0);

        // Total timeout: what is left of the customer's budget, minus the time needed to answer.
        if (protection.AttemptTimeoutMs > 0)
            pipeline.AddTimeout(new HttpTimeoutStrategyOptions { Name = "total", TimeoutGenerator = _ => new(TimeLeft(protection)) });

        if (protection.Attempts > 1) pipeline.AddRetry(Retry(protection));

        // Inside the retry, so it counts every attempt. It learns about SLOW calls only through the attempt timeout below.
        if (protection.CircuitBreaker)
            pipeline.AddCircuitBreaker(new HttpCircuitBreakerStrategyOptions
            {
                FailureRatio = 0.5,
                MinimumThroughput = 10,
                SamplingDuration = TimeSpan.FromSeconds(5),
                BreakDuration = TimeSpan.FromSeconds(protection.BreakSeconds),
            });

        if (protection.AttemptTimeoutMs > 0)
            pipeline.AddTimeout(new HttpTimeoutStrategyOptions { Name = "attempt", Timeout = protection.AttemptTimeout });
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
            ShouldHandle = args =>
            {
                if (args.AttemptNumber == 0) budget?.OnFirstAttempt();
                return new(args.AttemptNumber < retries
                    && HttpClientResiliencePredicates.IsTransient(args.Outcome)
                    && !IsOverloaded(args.Outcome.Result)
                    && (RequestBudget.Current is null || TimeLeft(protection).TotalMilliseconds > protection.RetryDelayMs)
                    && (budget is null || budget.TryTakeRetry()));
            },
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
