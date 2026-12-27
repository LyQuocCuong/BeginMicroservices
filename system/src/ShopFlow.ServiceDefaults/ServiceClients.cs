using System.Net;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Http.Resilience;
using Polly;
using ShopFlow.ServiceDefaults.Identity;

namespace ShopFlow.ServiceDefaults;

/// <summary>How a service protects itself from ONE neighbour. Override per environment with <c>Calls__inventory__AttemptTimeoutMs=500</c>.</summary>
public sealed class CallProtection
{
    public int AttemptTimeoutMs { get; set; } = 1000;

    /// <summary>
    /// Tries in total. 1 = no retry, and that is the default: only ONE tier of a chain may retry, or three tiers with three
    /// tries each turn one request into 27 (Lab 07, ADR-008). Today that tier is Ordering.
    /// </summary>
    public int Attempts { get; set; } = 1;

    /// <summary>Calls in progress at the same time (bulkhead). No queue: a waiting room would only hide the problem.</summary>
    public int MaxConcurrent { get; set; } = 100;

    public int BreakSeconds { get; set; } = 3;

    public TimeSpan AttemptTimeout => TimeSpan.FromMilliseconds(AttemptTimeoutMs);
}

public static class ServiceClientExtensions
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(100);

    /// <summary>Kept back from the budget, so that we can still answer our own caller after the call has failed.</summary>
    private static readonly TimeSpan Reserve = TimeSpan.FromMilliseconds(200);

    /// <summary>
    /// The one way to call a neighbour over HTTP: by name, with a bulkhead, a total and a per-attempt timeout, a circuit
    /// breaker, retries only when asked for, and the remaining time budget in a header.
    /// </summary>
    /// <param name="callAs">Whose rights the call uses. The name of the service is also the audience of the token.</param>
    public static IHttpClientBuilder AddServiceClient<TClient>(
        this IHostApplicationBuilder builder, string service, CallAs callAs, Action<CallProtection>? configure = null) where TClient : class
    {
        var protection = new CallProtection();
        configure?.Invoke(protection);
        builder.Configuration.GetSection($"Calls:{service}").Bind(protection);

        var client = builder.Services.AddHttpClient<TClient>(http =>
        {
            http.BaseAddress = new($"http://{service}");
            http.Timeout = Timeout.InfiniteTimeSpan;   // the pipeline below owns the time
        });
        // The first one is the outermost.
        if (callAs != CallAs.Nobody) client.AddHttpMessageHandler(services => ActivatorUtilities.CreateInstance<TokenHandler>(services, service, callAs));
        client.AddResilienceHandler("protection", pipeline => Configure(pipeline, protection));
        client.AddHttpMessageHandler(() => new BudgetHandler(protection.AttemptTimeout));
        client.AddHttpMessageHandler(() => new WholeAnswer());
        return client;
    }

    /// <summary>True when the neighbour did not answer, or our own protection said no. False when OUR caller gave up.</summary>
    public static bool IsUnavailable(this Exception ex, CancellationToken caller) =>
        ex is HttpRequestException or ExecutionRejectedException || (ex is OperationCanceledException && !caller.IsCancellationRequested);

    /// <summary>Strategies run in the order they are added, the outermost first.</summary>
    private static void Configure(ResiliencePipelineBuilder<HttpResponseMessage> pipeline, CallProtection protection)
    {
        pipeline.TimeProvider = TimeProvider.System;   // Polly takes the clock of the container: a test with a fake one would wait for ever (Lab 19)
        pipeline.AddConcurrencyLimiter(protection.MaxConcurrent, queueLimit: 0);
        pipeline.AddTimeout(new HttpTimeoutStrategyOptions { Name = "total", TimeoutGenerator = _ => new(TotalTimeout(protection)) });
        if (protection.Attempts > 1) pipeline.AddRetry(Retry(protection));
        pipeline.AddCircuitBreaker(new HttpCircuitBreakerStrategyOptions
        {
            FailureRatio = 0.5,
            MinimumThroughput = 10,
            SamplingDuration = TimeSpan.FromSeconds(5),
            BreakDuration = TimeSpan.FromSeconds(protection.BreakSeconds),
        });
        pipeline.AddTimeout(new HttpTimeoutStrategyOptions { Name = "attempt", Timeout = protection.AttemptTimeout });
    }

    /// <summary>
    /// HttpClient reads the body AFTER all handlers. A connection that breaks in the middle of the answer would be neither retried nor
    /// counted by the breaker, and a body that never ends would have no time limit (Lab 19). So the body is read in here.
    /// </summary>
    private sealed class WholeAnswer : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var response = await base.SendAsync(request, ct);
            try { await response.Content.LoadIntoBufferAsync(ct); return response; }
            catch { response.Dispose(); throw; }
        }
    }

    private static HttpRetryStrategyOptions Retry(CallProtection protection)
    {
        var budget = new RetryBudget(ratio: 0.1);
        var retries = protection.Attempts - 1;
        return new HttpRetryStrategyOptions
        {
            MaxRetryAttempts = retries,
            Delay = RetryDelay,
            BackoffType = DelayBackoffType.Exponential,
            UseJitter = true,
            ShouldHandle = args =>
            {
                if (args.AttemptNumber == 0) budget.OnFirstAttempt();
                return new(args.AttemptNumber < retries
                    && HttpClientResiliencePredicates.IsTransient(args.Outcome)
                    && !SaysItIsFull(args.Outcome.Result)
                    && budget.TryTakeRetry());
            },
        };
    }

    /// <summary>503 + Retry-After is an answer, not an accident: asking again at once makes it worse.</summary>
    private static bool SaysItIsFull(HttpResponseMessage? response) =>
        response is { StatusCode: HttpStatusCode.ServiceUnavailable, Headers.RetryAfter: not null };

    private static TimeSpan TotalTimeout(CallProtection protection)
    {
        var wanted = protection.AttemptTimeout * protection.Attempts + TimeSpan.FromSeconds(1);
        if (RequestBudget.Current is not { } budget) return wanted;
        var left = budget.Remaining - Reserve;
        // Never zero: Polly reads a timeout of zero as "no timeout".
        return left < TimeSpan.FromMilliseconds(1) ? TimeSpan.FromMilliseconds(1) : left < wanted ? left : wanted;
    }

    /// <summary>
    /// Limits retries to a share of the traffic: every call puts <paramref name="ratio"/> of a token in, every retry takes a whole
    /// one out. A few failures are all retried; when everything fails, the extra load stays near the ratio.
    /// </summary>
    private sealed class RetryBudget(double ratio)
    {
        private const double Reserve = 10;
        private readonly Lock _lock = new();
        private double _tokens = Reserve;

        public void OnFirstAttempt() { lock (_lock) _tokens = Math.Min(Reserve, _tokens + ratio); }

        public bool TryTakeRetry()
        {
            lock (_lock)
            {
                if (_tokens < 1) return false;
                _tokens--;
                return true;
            }
        }
    }
}
