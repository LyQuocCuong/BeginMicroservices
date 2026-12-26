using Microsoft.Extensions.Caching.Hybrid;

namespace ShopFlow.Catalog.Caching;

/// <summary>
/// Levels 3 to 5. Memory of this replica first, then Redis, then the database. For one key only ONE caller per replica loads;
/// the others wait for that result. Three replicas can still load three times: they do not know about each other.
/// </summary>
public sealed class HybridPages(HybridCache cache, CatalogSettings settings, CatalogMetrics metrics) : IPageCache
{
    public ValueTask<T?> GetAsync<T>(string key, string tag, Func<CancellationToken, Task<T?>> load, CancellationToken ct) where T : class
    {
        // TODO Lab 13 (2): one call to cache.GetOrCreateAsync with HybridCacheEntryOptions.
        //   Expiration (Redis): settings.Ttl with your jitter. LocalCacheExpiration (memory): settings.LocalTtl, but never longer than the first.
        //   Pass the tag: without it nothing can be invalidated later. Pass ct, and use the token that the factory receives inside it.
        //   metrics.Lookup("miss") when this request ran the load itself, "hit" in every other case.
        throw new NotImplementedException("TODO Lab 13 (2)");
    }

    public ValueTask InvalidateAsync(string tag, CancellationToken ct) =>
        // TODO Lab 13 (3a): one method of HybridCache. Afterwards look into Redis (redis-cli KEYS "catalog:*"): what was really deleted?
        throw new NotImplementedException("TODO Lab 13 (3)");

    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;
}
