using StackExchange.Redis;

namespace ShopFlow.FlashSale.Desks;

/// <summary>
/// A lock on ONE Redis node, with a time limit (a lease). It keeps most people out most of the time. It cannot stop a holder who sleeps
/// longer than the lease: that is the job of <see cref="Lease.Token"/> and of the database that checks it.
/// </summary>
public sealed class SaleLock(IConnectionMultiplexer redis, SaleKeys keys, SaleSettings settings, SaleCounters counters)
{
    /// <summary>Takes the lock only if it is free, and numbers every holder. Both in one step: 0 = somebody else has it.</summary>
    // TODO Lab 14 (3a): KEYS[1] is the lock, KEYS[2] the counter, ARGV[1] the owner, ARGV[2] the lease in milliseconds.
    //   One SET with two options takes the lock only if nobody has it AND gives it an end. If it worked, return the next number of the counter.
    private const string Acquire = "return redis.error_reply('TODO Lab 14 (3)')";

    /// <summary>Deletes the lock only if it is still ours. After the lease it may belong to somebody else.</summary>
    // TODO Lab 14 (3b): KEYS[1] is the lock, ARGV[1] the owner. A plain DEL is the bug.
    private const string Release = "return redis.error_reply('TODO Lab 14 (3)')";

    /// <returns>Null when the lock was not free within <see cref="SaleSettings.LockWait"/>.</returns>
    public async Task<Lease?> AcquireAsync(CancellationToken ct)
    {
        var owner = Guid.NewGuid().ToString("N");
        var giveUp = Environment.TickCount64 + (long)settings.LockWait.TotalMilliseconds;
        do
        {
            counters.LockAttempt();
            var token = (long)await redis.GetDatabase().ScriptEvaluateAsync(Acquire, [keys.Lock, keys.Fence], [owner, (long)settings.Lease.TotalMilliseconds]);
            if (token > 0) return new Lease(this, owner, token);
            await Task.Delay(Random.Shared.Next(5, 50), ct);
        } while (Environment.TickCount64 < giveUp);
        return null;
    }

    private Task ReleaseAsync(string owner) => redis.GetDatabase().ScriptEvaluateAsync(Release, [keys.Lock], [owner]);

    /// <param name="token">The fencing token: every new holder gets a higher one.</param>
    public sealed class Lease(SaleLock @lock, string owner, long token) : IAsyncDisposable
    {
        public long Token => token;
        public async ValueTask DisposeAsync() => await @lock.ReleaseAsync(owner);
    }
}
