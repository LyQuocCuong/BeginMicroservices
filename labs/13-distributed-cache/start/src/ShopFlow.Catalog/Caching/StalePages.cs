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

    public ValueTask<T?> GetAsync<T>(string key, string tag, Func<CancellationToken, Task<T?>> load, CancellationToken ct) where T : class
    {
        // TODO Lab 13 (7a): store Aged<T> instead of the page (Age() and Options() below are ready).
        //   Nothing cached: load and wait, as in TODO 2. Cached but FreshUntil is over: return the OLD page now and call StartRefresh.
        //   metrics.Lookup: "miss", "stale" or "hit".
        throw new NotImplementedException("TODO Lab 13 (7)");
    }

    public ValueTask InvalidateAsync(string tag, CancellationToken ct) =>
        // TODO Lab 13 (7b): a changed price must never be served stale. The same call as in TODO 3a is enough. Why?
        throw new NotImplementedException("TODO Lab 13 (7)");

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

    private Task RefreshAsync<T>(string key, string tag, Func<CancellationToken, Task<T?>> load, CancellationToken ct) where T : class
    {
        // TODO Lab 13 (7c): look in Redis first, another replica may have finished this work: GetOrCreateAsync with the flags
        //   DisableLocalCacheRead and DisableUnderlyingData returns null instead of loading. Not there, or not fresh: load and SetAsync.
        throw new NotImplementedException("TODO Lab 13 (7)");
    }

    private Aged<T> Age<T>(T? page) where T : class => new(page, clock.GetUtcNow() + Expiry.WithJitter(settings.Ttl));

    private HybridCacheEntryOptions Options(HybridCacheEntryFlags flags = HybridCacheEntryFlags.None) =>
        new() { Expiration = settings.KeepStale, LocalCacheExpiration = settings.KeepStale, Flags = flags };
}
