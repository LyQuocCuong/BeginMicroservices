using StackExchange.Redis;

namespace ShopFlow.FlashSale.Desks;

/// <summary>
/// Version 4: the decision is made in the memory of Redis, in one script that nobody can interrupt. The same script writes the purchase
/// into a stream, so there is no moment in which the phone is gone and nobody knows for whom.
/// </summary>
public sealed class RedisLuaDesk(IConnectionMultiplexer redis, SaleKeys keys) : ISaleDesk
{
    private const string Sell = """
        if redis.call('EXISTS', KEYS[4]) == 1 then return 'Closed' end
        if redis.call('SISMEMBER', KEYS[2], ARGV[1]) == 1 then return 'AlreadyBought' end
        local stock = tonumber(redis.call('GET', KEYS[1]))
        if not stock then return 'Closed' end
        if stock <= 0 then return 'SoldOut' end
        redis.call('DECR', KEYS[1])
        redis.call('SADD', KEYS[2], ARGV[1])
        redis.call('XADD', KEYS[3], '*', 'customer', ARGV[1])
        return 'Reserved'
        """;

    public async Task<BuyOutcome> BuyAsync(long customerId, CancellationToken ct) =>
        Enum.Parse<BuyOutcome>((string)(await redis.GetDatabase().ScriptEvaluateAsync(Sell, [keys.Stock, keys.Buyers, keys.Orders, keys.Closed], [customerId]))!);
}

/// <summary>
/// What the team wrote first: take the phone in Redis, then write to PostgreSQL. A process that dies between the two takes a phone with it.
/// Only for Break and Fix.
/// </summary>
public sealed class RedisTwoStepsDesk(IConnectionMultiplexer redis, SaleKeys keys, SaleDatabase database, ITrouble trouble) : ISaleDesk
{
    public async Task<BuyOutcome> BuyAsync(long customerId, CancellationToken ct)
    {
        var cache = redis.GetDatabase();
        if (await cache.KeyExistsAsync(keys.Closed)) return BuyOutcome.Closed;
        if (!await cache.SetAddAsync(keys.Buyers, customerId)) return BuyOutcome.AlreadyBought;
        if (await cache.StringDecrementAsync(keys.Stock) < 0)
        {
            await cache.StringIncrementAsync(keys.Stock);
            await cache.SetRemoveAsync(keys.Buyers, customerId);
            return BuyOutcome.SoldOut;
        }
        await trouble.AtAsync(SaleStep.AfterDecrement);
        await database.StorePurchasesAsync([customerId], ct);
        return BuyOutcome.Sold;
    }
}
