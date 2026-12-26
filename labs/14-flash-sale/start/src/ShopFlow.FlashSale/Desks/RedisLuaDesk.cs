using StackExchange.Redis;

namespace ShopFlow.FlashSale.Desks;

/// <summary>
/// Version 4: the decision is made in the memory of Redis, in one script that nobody can interrupt. The same script writes the purchase
/// into a stream, so there is no moment in which the phone is gone and nobody knows for whom.
/// </summary>
public sealed class RedisLuaDesk(IConnectionMultiplexer redis, SaleKeys keys) : ISaleDesk
{
    // TODO Lab 14 (4): KEYS = stock, buyers (set), orders (stream), closed. ARGV[1] = customer. Return the name of a BuyOutcome.
    //   Closed when the key "closed" exists, or when there is no stock key: "missing" must never mean "full".
    //   AlreadyBought before SoldOut: somebody who asks twice because the answer got lost HAS a phone.
    //   Otherwise take one phone, remember the buyer, and add an entry with the field "customer" to the stream: all of it in this script.
    private const string Sell = "return redis.error_reply('TODO Lab 14 (4)')";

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
