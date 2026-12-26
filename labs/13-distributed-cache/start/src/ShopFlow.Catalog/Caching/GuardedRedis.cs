using Microsoft.Extensions.Caching.Distributed;
using Polly;

namespace ShopFlow.Catalog.Caching;

/// <summary>
/// Redis as an OPTIONAL dependency (level 4). A cache that answers in seconds is worse than no cache: give up early, and stop asking
/// for a while after repeated failures. Callers treat every exception from here as "not in the cache".
/// </summary>
public sealed class GuardedRedis(IDistributedCache redis, CatalogSettings settings, CatalogMetrics metrics, TimeProvider clock) : IDistributedCache
{
    // TODO Lab 13 (5): a Polly pipeline with two strategies. Decide which one is the outer one: the other one must report "too slow" to it.
    //   Timeout: settings.RedisTimeout.
    //   Circuit breaker: open when half of at least 10 calls within 5 seconds failed, stay open for settings.RedisBreak.
    private readonly ResiliencePipeline _pipeline = new ResiliencePipelineBuilder { TimeProvider = clock }.Build();

    public Task<byte[]?> GetAsync(string key, CancellationToken token = default) => RunAsync(ct => redis.GetAsync(key, ct), token);

    public Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions options, CancellationToken token = default) =>
        RunAsync(ct => Done(redis.SetAsync(key, value, options, ct)), token);

    public Task RefreshAsync(string key, CancellationToken token = default) => RunAsync(ct => Done(redis.RefreshAsync(key, ct)), token);
    public Task RemoveAsync(string key, CancellationToken token = default) => RunAsync(ct => Done(redis.RemoveAsync(key, ct)), token);

    // Never used here: HybridCache and CacheAside only call the async methods.
    public byte[]? Get(string key) => throw new NotSupportedException();
    public void Set(string key, byte[] value, DistributedCacheEntryOptions options) => throw new NotSupportedException();
    public void Refresh(string key) => throw new NotSupportedException();
    public void Remove(string key) => throw new NotSupportedException();

    private async Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> call, CancellationToken token)
    {
        try
        {
            // TODO Lab 13 (5): run the call through _pipeline. StackExchange.Redis does not stop when the token is cancelled,
            //   so stop waiting for IT (Task.WaitAsync). Then make a dead connection fail at once: BacklogPolicy in CatalogApp.RedisOptions.
            throw new NotImplementedException("TODO Lab 13 (5)");
        }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            metrics.RedisFailure();
            throw;
        }
    }

    private static async Task<bool> Done(Task task) { await task; return true; }
}
