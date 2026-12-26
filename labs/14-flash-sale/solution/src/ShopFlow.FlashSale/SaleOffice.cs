using ShopFlow.FlashSale.Handover;
using StackExchange.Redis;

namespace ShopFlow.FlashSale;

/// <summary>The state of the sale on both sides.</summary>
public sealed record SaleState(string Desk, int Total, int Stock, int Purchases, int? RedisStock, long RedisBuyers, long OnTheWay, long Conflicts, long LockAttempts)
{
    public int Oversold => Math.Max(0, Purchases - Total);
}

/// <summary>Opens a sale and tells how it is going.</summary>
public sealed class SaleOffice(IConnectionMultiplexer redis, SaleKeys keys, SaleDatabase database, OrderHandover handover, SaleSettings settings, SaleCounters counters, TimeProvider clock)
{
    /// <summary>Starts from zero: removes the purchases and the Redis keys of an earlier sale of this item.</summary>
    public async Task OpenAsync(int total, CancellationToken ct = default)
    {
        var cache = redis.GetDatabase();
        await cache.KeyDeleteAsync(keys.All);
        await database.OpenSaleAsync(total, ct);
        await handover.EnsureGroupAsync();
        await cache.StringSetAsync(keys.QueueOpened, clock.GetUtcNow().ToUnixTimeMilliseconds());
        await cache.StringSetAsync(keys.Stock, total);   // last: this opens the door
    }

    public async Task<SaleState> StateAsync(CancellationToken ct = default)
    {
        var cache = redis.GetDatabase();
        var (total, stock, purchases, _) = await database.CountAsync(ct);
        var groups = await cache.KeyExistsAsync(keys.Orders) ? await cache.StreamGroupInfoAsync(keys.Orders) : [];
        return new(settings.Desk.ToString(), total, stock, purchases, (int?)await cache.StringGetAsync(keys.Stock), await cache.SetLengthAsync(keys.Buyers),
            groups.Sum(group => group.PendingMessageCount + (group.Lag ?? 0)), counters.Conflicts, counters.LockAttempts);
    }
}
