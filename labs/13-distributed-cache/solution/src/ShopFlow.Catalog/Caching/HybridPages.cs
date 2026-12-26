using Microsoft.Extensions.Caching.Hybrid;

namespace ShopFlow.Catalog.Caching;

/// <summary>
/// Levels 3 to 5. Memory of this replica first, then Redis, then the database. For one key only ONE caller per replica loads;
/// the others wait for that result. Three replicas can still load three times: they do not know about each other.
/// </summary>
public sealed class HybridPages(HybridCache cache, CatalogSettings settings, CatalogMetrics metrics) : IPageCache
{
    public async ValueTask<T?> GetAsync<T>(string key, string tag, Func<CancellationToken, Task<T?>> load, CancellationToken ct) where T : class
    {
        var ttl = Expiry.WithJitter(settings.Ttl);
        var options = new HybridCacheEntryOptions { Expiration = ttl, LocalCacheExpiration = Min(ttl, settings.LocalTtl) };
        var loaded = false;
        var page = await cache.GetOrCreateAsync(key, async token =>
        {
            loaded = true;
            return await load(token);
        }, options, [tag], ct);
        metrics.Lookup(loaded ? "miss" : "hit");
        return page;
    }

    public ValueTask InvalidateAsync(string tag, CancellationToken ct) => cache.RemoveByTagAsync(tag, ct);

    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;
}
