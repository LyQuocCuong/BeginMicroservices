using System.Collections.Concurrent;
using System.ComponentModel;
using Microsoft.Extensions.Caching.Hybrid;

namespace ShopFlow.Catalog.Caching;

/// <summary>What is stored: the page and the moment from which a newer one should be fetched. Page = null: "does not exist".</summary>
[ImmutableObject(true)]
public sealed record Aged<T>(T? Page, DateTimeOffset FreshUntil) where T : class;

/// <summary>
/// HybridCache (memory, then Redis, then ONE load per key and replica) plus the two things it does not have in 10.x:
/// stale-while-revalidate and fail-safe. A page that is no longer fresh is still returned at once, and one background task fetches the
/// new one. If that fails, the old page stays (Lab 13).
/// </summary>
public sealed class StalePages(HybridCache cache, CacheSettings settings, CacheMetrics metrics, TimeProvider clock)
{
    private readonly ConcurrentDictionary<string, Task> _refreshing = new();

    /// <param name="tag">What <see cref="InvalidateAsync"/> is called with when this page is out of date.</param>
    public async ValueTask<T?> GetAsync<T>(string key, string tag, Func<CancellationToken, Task<T?>> load, CancellationToken ct) where T : class
    {
        var loaded = false;
        var entry = await cache.GetOrCreateAsync(key, async token =>
        {
            loaded = true;
            return Age(await load(token));
        }, Options(), [tag], ct);

        var stale = entry.FreshUntil <= clock.GetUtcNow();
        metrics.Lookup(loaded ? "miss" : stale ? "stale" : "hit");
        if (stale) StartRefresh(key, tag, load);
        return entry.Page;
    }

    /// <summary>For this replica and for Redis. The memory of the other replicas is out of reach: <see cref="PriceChanges"/> tells them.</summary>
    public ValueTask InvalidateAsync(string tag) => cache.RemoveByTagAsync(tag);

    /// <summary>For tests: the refreshes that run right now.</summary>
    public Task RefreshesAsync() => Task.WhenAll(_refreshing.Values);

    private void StartRefresh<T>(string key, string tag, Func<CancellationToken, Task<T?>> load) where T : class
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_refreshing.TryAdd(key, done.Task)) return;
        _ = Task.Run(async () =>
        {
            // Not the token of the request: the customer who found the old page is already gone.
            try { await RefreshAsync(key, tag, load, CancellationToken.None); }
            catch { metrics.RefreshFailed(); }   // the old page stays; a later request tries again
            finally { _refreshing.TryRemove(key, out _); done.SetResult(); }
        });
    }

    private async Task RefreshAsync<T>(string key, string tag, Func<CancellationToken, Task<T?>> load, CancellationToken ct) where T : class
    {
        // Another replica may have done the work already: look in Redis first, past our own memory and without loading.
        var shared = await cache.GetOrCreateAsync<Aged<T>?>(key, _ => new((Aged<T>?)null),
            Options(HybridCacheEntryFlags.DisableLocalCacheRead | HybridCacheEntryFlags.DisableUnderlyingData), [tag], ct);
        if (shared is not null && shared.FreshUntil > clock.GetUtcNow()) return;

        await cache.SetAsync(key, Age(await load(ct)), Options(), [tag], ct);
    }

    /// <summary>Between 80% and 120% of the TTL: pages stored in the same second do not expire in the same second.</summary>
    private Aged<T> Age<T>(T? page) where T : class => new(page, clock.GetUtcNow() + settings.Ttl * (0.8 + Random.Shared.NextDouble() * 0.4));

    private HybridCacheEntryOptions Options(HybridCacheEntryFlags flags = HybridCacheEntryFlags.None) =>
        new() { Expiration = settings.KeepStale, LocalCacheExpiration = settings.KeepStale, Flags = flags };
}
