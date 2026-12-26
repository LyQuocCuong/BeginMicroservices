using ShopFlow.FlashSale.Handover;
using StackExchange.Redis;

namespace ShopFlow.FlashSale;

/// <param name="StoredLate">Redis had promised a phone, PostgreSQL did not know. Stored now.</param>
/// <param name="ForgottenByRedis">In PostgreSQL, but no longer in Redis. These customers could have bought a second time.</param>
/// <param name="Overpromised">Promised by Redis when no phone was left. A person has to decide.</param>
public sealed record ReconcileReport(int StoredLate, int ForgottenByRedis, long[] Overpromised, int? RedisStockBefore, int StockAfter);

/// <summary>
/// Makes Redis and PostgreSQL say the same again. PostgreSQL decides: Redis is rebuilt from it, never the other way round. The sale is closed for the
/// moment it takes. If this dies halfway, the sale stays closed and the next run starts from the beginning.
/// </summary>
public sealed class Reconciler(IConnectionMultiplexer redis, SaleKeys keys, SaleDatabase database, OrderHandover handover)
{
    public async Task<ReconcileReport> RunAsync(CancellationToken ct)
    {
        var cache = redis.GetDatabase();
        await cache.StringSetAsync(keys.Closed, "reconcile");
        await handover.EnsureGroupAsync();
        await handover.DrainAsync(ct);

        var promised = (await cache.SetMembersAsync(keys.Buyers)).Select(value => (long)value).ToHashSet();
        var stored = (await database.BuyersAsync(ct)).ToHashSet();
        var (total, _, _, fence) = await database.CountAsync(ct);

        var missing = promised.Except(stored).Order().ToArray();
        var free = Math.Max(0, total - stored.Count);
        var (late, overpromised) = (missing.Take(free).ToArray(), missing.Skip(free).ToArray());
        await database.StorePurchasesAsync(late, ct);
        var forgotten = stored.Except(promised).ToArray();
        await cache.SetAddAsync(keys.Buyers, [.. forgotten.Select(customer => (RedisValue)customer)]);

        var left = Math.Max(0, total - stored.Count - late.Length);
        await database.ScalarAsync<int>("UPDATE sale_item SET stock = $2 WHERE item_id = $1", ct, database.Item, left);
        var before = (int?)await cache.StringGetSetAsync(keys.Stock, left);
        // A Redis that lost its counter would hand out tokens that PostgreSQL has already seen.
        if ((long)await cache.StringGetAsync(keys.Fence) < fence) await cache.StringSetAsync(keys.Fence, fence);
        await cache.KeyDeleteAsync(left > 0 ? [keys.Closed, keys.QueueOver] : [keys.Closed]);
        return new(late.Length, forgotten.Length, overpromised, before, left);
    }
}
