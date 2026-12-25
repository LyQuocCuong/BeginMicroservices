using System.Collections.Concurrent;
using ShopFlow.Payment;

namespace ShopFlow.Lab07.Tests;

/// <summary>A bank that does what the test says: answers, fails, or keeps everybody waiting until <see cref="Release"/>.</summary>
public sealed class FakeBank : ICardProvider
{
    private readonly ConcurrentDictionary<string, string> _receipts = new();
    private readonly SemaphoreSlim _arrivals = new(0);
    private TaskCompletionSource _open = Opened();
    private int _calls;

    public bool Broken { get; set; }
    public int Calls => Volatile.Read(ref _calls);

    /// <summary>How many times money moved.</summary>
    public int Charges => _receipts.Count;

    public void Hold() => _open = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    public void Release() => _open.TrySetResult();

    /// <summary>Waits until this many more requests have reached the bank.</summary>
    public async Task ArrivedAsync(int count, CancellationToken ct)
    {
        for (var i = 0; i < count; i++)
            if (!await _arrivals.WaitAsync(TimeSpan.FromSeconds(10), ct)) throw new TimeoutException("The bank was not asked");
    }

    public async Task<ProviderAnswer> ChargeAsync(string idempotencyKey, decimal amount, CancellationToken ct)
    {
        var open = _open.Task;
        Interlocked.Increment(ref _calls);
        _arrivals.Release();
        await open.WaitAsync(ct);
        if (Broken) throw new ProviderException("system error");
        return amount > SimulatedCardProvider.CardLimit
            ? new ProviderAnswer(false, null)
            : new ProviderAnswer(true, _receipts.GetOrAdd(idempotencyKey, _ => Guid.NewGuid().ToString("N")));
    }

    private static TaskCompletionSource Opened()
    {
        var open = new TaskCompletionSource();
        open.SetResult();
        return open;
    }
}
