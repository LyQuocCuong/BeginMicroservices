using System.Collections.Concurrent;

namespace ShopFlow.Payment;

public sealed record ProviderAnswer(bool Approved, string? Receipt);

/// <summary>The bank refused or broke before it touched any money: safe to try again with the same key.</summary>
public sealed class ProviderException(string message) : Exception(message);

/// <summary>The company that moves the money. A real adapter (Stripe, VNPay ...) implements the same interface.</summary>
public interface ICardProvider
{
    /// <param name="idempotencyKey">The provider charges once per key, however often it is asked.</param>
    Task<ProviderAnswer> ChargeAsync(string idempotencyKey, decimal amount, CancellationToken ct);
}

/// <summary>What the simulator does at this moment. Changed at runtime with <c>PUT /simulator</c>.</summary>
public sealed record SimulatorSettings(int DelayMs = 100, double FailureRate = 0);

/// <summary>A pretend bank with a configurable delay and failure rate. It remembers every charge, like the statement of a customer.</summary>
public sealed class SimulatedCardProvider(TimeProvider time) : ICardProvider
{
    public const decimal CardLimit = 50_000_000;

    private readonly ConcurrentDictionary<string, string> _receipts = new();
    private long _calls;

    public SimulatorSettings Settings { get; set; } = new();
    public long Calls => Interlocked.Read(ref _calls);

    /// <summary>How many times money really moved.</summary>
    public int Charges => _receipts.Count;

    public async Task<ProviderAnswer> ChargeAsync(string idempotencyKey, decimal amount, CancellationToken ct)
    {
        Interlocked.Increment(ref _calls);
        var (delayMs, failureRate) = Settings;
        if (Random.Shared.NextDouble() < failureRate) throw new ProviderException("The bank answered 'system error'");
        await Task.Delay(TimeSpan.FromMilliseconds(delayMs), time, ct);
        return amount > CardLimit
            ? new ProviderAnswer(false, null)
            : new ProviderAnswer(true, _receipts.GetOrAdd(idempotencyKey, _ => $"R-{Guid.NewGuid():N}"));
    }
}
