using System.Text.Json;
using Microsoft.Extensions.Caching.Distributed;

namespace ShopFlow.Catalog.Caching;

/// <summary>Levels 1 and 2, the way it is usually written: look in Redis, otherwise load and store. Nobody coordinates the ones who miss.</summary>
public sealed class CacheAside(IDistributedCache redis, CatalogSettings settings, CatalogMetrics metrics) : IPageCache
{
    public async ValueTask<T?> GetAsync<T>(string key, string tag, Func<CancellationToken, Task<T?>> load, CancellationToken ct) where T : class
    {
        if (await TryReadAsync(key, ct) is { } bytes)
        {
            metrics.Lookup("hit");
            return JsonSerializer.Deserialize<T>(bytes);
        }

        metrics.Lookup("miss");
        var page = await load(ct);
        var ttl = settings.Jitter ? Expiry.WithJitter(settings.Ttl) : settings.Ttl;
        await TryWriteAsync(key, JsonSerializer.SerializeToUtf8Bytes(page), ttl, ct);
        return page;
    }

    /// <summary>There are no tags here: only the page whose key equals the tag is removed. Lists that show the product stay old.</summary>
    public async ValueTask InvalidateAsync(string tag, CancellationToken ct) => await redis.RemoveAsync(tag, ct);

    private async Task<byte[]?> TryReadAsync(string key, CancellationToken ct)
    {
        try { return await redis.GetAsync(key, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { metrics.RedisFailure(); return null; }
    }

    private async Task TryWriteAsync(string key, byte[] value, TimeSpan ttl, CancellationToken ct)
    {
        try { await redis.SetAsync(key, value, new() { AbsoluteExpirationRelativeToNow = ttl }, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { metrics.RedisFailure(); }
    }
}
