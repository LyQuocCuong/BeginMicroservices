using System.Collections.Concurrent;
using System.ComponentModel;
using Microsoft.Extensions.Caching.Hybrid;

namespace ShopFlow.Catalog.Caching;

/// <summary>What is stored: the page and the moment from which a newer one should be fetched.</summary>
[ImmutableObject(true)]
public sealed record Aged<T>(T? Page, DateTimeOffset FreshUntil) where T : class;

/// <summary>
/// Level 6: stale-while-revalidate and fail-safe on top of HybridCache, which has neither in 10.x. A page that is no longer fresh
/// is still returned at once, and ONE background task per key and replica fetches the new one. If that fails, the old page stays.
/// </summary>
public sealed class StalePages(HybridCache cache, CatalogSettings settings, CatalogMetrics metrics, TimeProvider clock) : IPageCache
{
    private readonly ConcurrentDictionary<string, Task> _refreshing = new();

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

    public ValueTask InvalidateAsync(string tag, CancellationToken ct) => cache.RemoveByTagAsync(tag, ct);

    /// <summary>For tests: the refreshes that run right now.</summary>
    public Task RefreshesAsync() => Task.WhenAll(_refreshing.Values);

    private void StartRefresh<T>(string key, string tag, Func<CancellationToken, Task<T?>> load) where T : class
    {
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_refreshing.TryAdd(key, start.Task)) return;
        _ = Task.Run(async () =>
        {
            // Not the token of the request: the customer who found the old page is already gone.
            try { await RefreshAsync(key, tag, load, CancellationToken.None); }
            catch { metrics.RefreshFailed(); }   // the old page stays; a later request tries again
            finally { _refreshing.TryRemove(key, out _); start.SetResult(); }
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

    private Aged<T> Age<T>(T? page) where T : class => new(page, clock.GetUtcNow() + Expiry.WithJitter(settings.Ttl));

    private HybridCacheEntryOptions Options(HybridCacheEntryFlags flags = HybridCacheEntryFlags.None) =>
        new() { Expiration = settings.KeepStale, LocalCacheExpiration = settings.KeepStale, Flags = flags };
}
