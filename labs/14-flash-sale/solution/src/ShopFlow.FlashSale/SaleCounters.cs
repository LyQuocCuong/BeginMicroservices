namespace ShopFlow.FlashSale;

/// <summary>Work that the customer never sees: attempts that were thrown away.</summary>
public sealed class SaleCounters
{
    private long _conflicts, _lockAttempts;

    public long Conflicts => Volatile.Read(ref _conflicts);
    public long LockAttempts => Volatile.Read(ref _lockAttempts);
    public void Conflict() => Interlocked.Increment(ref _conflicts);
    public void LockAttempt() => Interlocked.Increment(ref _lockAttempts);
}
