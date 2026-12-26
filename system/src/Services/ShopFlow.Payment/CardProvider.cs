using Microsoft.Extensions.Options;
using Polly;
using Polly.CircuitBreaker;

namespace ShopFlow.Payment;

public sealed record CardAnswer(bool Approved, string? Receipt);

/// <summary>The bank refused or broke before it touched any money.</summary>
public sealed class CardProviderException(string message) : Exception(message);

/// <summary>The company that moves the money. A real adapter (Stripe, VNPay ...) implements the same interface.</summary>
public interface ICardProvider
{
    /// <param name="idempotencyKey">The provider charges once per key, however often it is asked.</param>
    Task<CardAnswer> ChargeAsync(string idempotencyKey, decimal amount, CancellationToken ct);
}

/// <summary>Read again for every charge: a changed appsettings.json (or mounted ConfigMap) works without a restart.</summary>
public sealed class CardProviderOptions
{
    public int DelayMs { get; set; } = 100;
    public double FailureRate { get; set; }
    public decimal CardLimit { get; set; } = 50_000_000;

    // Our side of the line.
    public int TimeoutMs { get; set; } = 3000;
    /// <summary>Charges the bank lets one replica run at the same time.</summary>
    public int Sessions { get; set; } = 10;
}

/// <summary>A pretend bank. The receipt is computed from the key, so the same key gives the same receipt after a restart and in every replica.</summary>
public sealed class SimulatedCardProvider(IOptionsMonitor<CardProviderOptions> options) : ICardProvider
{
    public async Task<CardAnswer> ChargeAsync(string idempotencyKey, decimal amount, CancellationToken ct)
    {
        var bank = options.CurrentValue;
        if (Random.Shared.NextDouble() < bank.FailureRate) throw new CardProviderException("The bank answered 'system error'");
        await Task.Delay(bank.DelayMs, ct);
        return amount > bank.CardLimit ? new CardAnswer(false, null) : new CardAnswer(true, $"R-{idempotencyKey}");
    }
}

/// <summary>
/// The bank behind a bulkhead, a circuit breaker and a timeout (Lab 07). No retry in here: the queue is the tier that retries,
/// see Program.cs. A timeout means "unknown", and asking again with the same key is safe.
/// </summary>
public sealed class CardGate(ICardProvider provider, IOptions<CardProviderOptions> options)
{
    private readonly ResiliencePipeline _pipeline = new ResiliencePipelineBuilder()
        .AddConcurrencyLimiter(options.Value.Sessions, queueLimit: 1000)   // a queue is fine here: no customer is waiting
        .AddCircuitBreaker(new CircuitBreakerStrategyOptions
        {
            FailureRatio = 0.5, MinimumThroughput = 10, SamplingDuration = TimeSpan.FromSeconds(10), BreakDuration = TimeSpan.FromSeconds(5),
        })
        .AddTimeout(TimeSpan.FromMilliseconds(options.Value.TimeoutMs))
        .Build();

    public Task<CardAnswer> ChargeAsync(string idempotencyKey, decimal amount, CancellationToken ct) =>
        _pipeline.ExecuteAsync(async token => await provider.ChargeAsync(idempotencyKey, amount, token), ct).AsTask();
}
