using ShopFlow.Catalog.Caching;
using StackExchange.Redis;

namespace ShopFlow.Catalog;

/// <summary>
/// A price change: database first, then this replica and Redis, then a message to the other replicas. The memory of the others is out of
/// reach for HybridCache, so each of them has to hear about the change and invalidate its own copy.
/// </summary>
public sealed class PriceChanges(CatalogDatabase database, IPageCache cache, IConnectionMultiplexer redis, CatalogSettings settings, CatalogMetrics metrics)
    : IHostedService
{
    private static readonly RedisChannel Channel = RedisChannel.Literal("catalog:invalidate");
    private readonly string _me = Guid.NewGuid().ToString("N");

    public async Task<bool> ChangeAsync(int productId, decimal price, CancellationToken ct)
    {
        // Commit first. The other way round, a reader between the two steps would put the old price back into the cache.
        if (await database.SetPriceAsync(productId, price, ct) is not { } category) return false;

        foreach (var tag in new[] { Storefront.ProductTag(productId), Storefront.CategoryTag(category) })
        {
            await InvalidateHereAsync(tag);
            // TODO Lab 13 (3b): when settings.Broadcast and settings.Hybrid are on, tell the other replicas which tag is out of date.
            //   Redis pub/sub on Channel. Say who the sender is (_me): this replica has already done its part.
            //   The price is committed: a RedisException here is counted (metrics.RedisFailure), not thrown.
        }
        return true;
    }

    public Task StartAsync(CancellationToken ct)
    {
        // TODO Lab 13 (3c): under the same two settings, subscribe to Channel (redis.GetSubscriber()) and invalidate every tag
        //   that another replica reports on THIS replica.
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;

    /// <summary>The price is already committed. A cache problem must not turn that into an error: the page is old until its TTL.</summary>
    private async Task InvalidateHereAsync(string tag)
    {
        metrics.Invalidated();
        try { await cache.InvalidateAsync(tag, CancellationToken.None); }
        catch (Exception ex) when (ex is not NotImplementedException) { metrics.RedisFailure(); }
    }
}
