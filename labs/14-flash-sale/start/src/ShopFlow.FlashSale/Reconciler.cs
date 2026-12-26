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
    public Task<ReconcileReport> RunAsync(CancellationToken ct)
    {
        // TODO Lab 14 (6): in this order:
        //   1. Close the sale (keys.Closed). Make sure that the group exists, then handover.DrainAsync.
        //   2. Compare keys.Buyers with database.BuyersAsync.
        //      Only in Redis: store them, as long as total - purchases allows it. The rest is Overpromised.
        //      Only in PostgreSQL: Redis forgot them, add them to the set.
        //   3. The stock is calculated, never copied: total - purchases. Write it to PostgreSQL and to Redis.
        //   4. If the lock counter (keys.Fence) is behind the fence in PostgreSQL, move it forward.
        //   5. Open again: delete keys.Closed, and keys.QueueOver when there are phones left.
        throw new NotImplementedException("TODO Lab 14 (6)");
    }
}
