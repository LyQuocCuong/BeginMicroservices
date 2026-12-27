using Polly;
using ShopFlow.Catalog.Caching;
using StackExchange.Redis;

namespace ShopFlow.Catalog;

/// <summary>
/// A price change: database first, then this replica and Redis, then a message to the other replicas. HybridCache cannot reach the
/// memory of the others, so each of them has to hear about the change and invalidate its own copy. A lost message (pub/sub keeps
/// nothing) means an old price on the page until the TTL, never on an order: orders ask <see cref="PriceService"/>.
/// </summary>
public sealed class PriceChanges(ProductStore products, StalePages pages, RedisConnection redis, CacheSettings settings, CacheMetrics metrics) : BackgroundService
{
    private static readonly RedisChannel Channel = RedisChannel.Literal("catalog:invalidate");
    private readonly string _me = Guid.NewGuid().ToString("N");

    /// <summary>False: there is no such product.</summary>
    public async Task<bool> ChangeAsync(string sku, decimal price, CancellationToken ct)
    {
        // Commit first. The other way round, a reader between the two steps would put the old price back into the cache.
        if (!await products.SetPriceAsync(sku, price, ct)) return false;

        foreach (var tag in new[] { ProductPages.TagOf(sku), ProductPages.ListTag })
        {
            await InvalidateHereAsync(tag);
            await TryAsync(async () => await (await redis.GetAsync()).GetSubscriber().PublishAsync(Channel, $"{_me}|{tag}"));
        }
        return true;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!await TryAsync(ListenAsync)) await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
    }

    private async Task ListenAsync() => (await (await redis.GetAsync()).GetSubscriber().SubscribeAsync(Channel)).OnMessage(async message =>
    {
        if (((string)message.Message!).Split('|', 2) is [var sender, var tag] && sender != _me) await InvalidateHereAsync(tag);
    });

    private Task InvalidateHereAsync(string tag) => TryAsync(async () => await pages.InvalidateAsync(tag));

    /// <summary>The price is already committed. A problem with the cache must not turn that into an error.</summary>
    private async Task<bool> TryAsync(Func<Task> action)
    {
        try { await action().WaitAsync(settings.RedisTimeout); return true; }
        // The last one is the pipeline in GuardedRedis: out of time, or the circuit is open.
        catch (Exception ex) when (ex is RedisException or TimeoutException or ExecutionRejectedException) { metrics.RedisFailed(); return false; }
    }
}
