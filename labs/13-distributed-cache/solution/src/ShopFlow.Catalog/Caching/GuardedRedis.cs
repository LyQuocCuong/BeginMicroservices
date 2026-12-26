using Microsoft.Extensions.Caching.Distributed;
using Polly;
using Polly.CircuitBreaker;

namespace ShopFlow.Catalog.Caching;

/// <summary>
/// Redis as an OPTIONAL dependency (level 4). A cache that answers in seconds is worse than no cache: give up early, and stop asking
/// for a while after repeated failures. Callers treat every exception from here as "not in the cache".
/// </summary>
public sealed class GuardedRedis(IDistributedCache redis, CatalogSettings settings, CatalogMetrics metrics, TimeProvider clock) : IDistributedCache
{
    private readonly ResiliencePipeline _pipeline = new ResiliencePipelineBuilder { TimeProvider = clock }
        // Outside the timeout: without the timeout a slow Redis would never count as a failure.
        .AddCircuitBreaker(new CircuitBreakerStrategyOptions
        {
            FailureRatio = 0.5,
            MinimumThroughput = 10,
            SamplingDuration = TimeSpan.FromSeconds(5),
            BreakDuration = settings.RedisBreak,
        })
        .AddTimeout(settings.RedisTimeout)
        .Build();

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
            // WaitAsync: StackExchange.Redis does not stop waiting when a token is cancelled, so we stop waiting for IT.
            return await _pipeline.ExecuteAsync(async ct => await call(ct).WaitAsync(ct), token);
        }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            metrics.RedisFailure();
            throw;
        }
    }

    private static async Task<bool> Done(Task task) { await task; return true; }
}
