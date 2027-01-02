using Polly;
using Polly.CircuitBreaker;
using Polly.Timeout;
using StackExchange.Redis;

namespace ShopFlow.Checkout;

public interface IPriceCache
{
    Task<decimal?> GetAsync(string product);
    Task SetAsync(string product, decimal price);
}

public sealed class RedisPrices(IConnectionMultiplexer redis) : IPriceCache
{
    public async Task<decimal?> GetAsync(string product) => (decimal?)await redis.GetDatabase().StringGetAsync($"price:{product}");
    public Task SetAsync(string product, decimal price) => redis.GetDatabase().StringSetAsync($"price:{product}", (double)price, TimeSpan.FromMinutes(1));
}

/// <summary>The cache makes checkout faster. It must never make it slower.</summary>
public sealed class Prices(IPriceCache cache, IOrderStore store)
{
    private readonly ResiliencePipeline pipeline = new ResiliencePipelineBuilder()
        // The breaker counts what throws. A cache that answers after two seconds throws nothing, so the timeout below has to make a failure of it.
        .AddCircuitBreaker(new CircuitBreakerStrategyOptions { FailureRatio = 0.5, MinimumThroughput = 10, SamplingDuration = TimeSpan.FromSeconds(2), BreakDuration = TimeSpan.FromSeconds(5) })
        .AddTimeout(TimeSpan.FromMilliseconds(50))
        .Build();

    public async Task<decimal?> OfAsync(string product, CancellationToken ct)
    {
        try
        {
            // The Redis client takes no token. WaitAsync gives up waiting; the answer that comes later is thrown away.
            var cached = await pipeline.ExecuteAsync(async token => await cache.GetAsync(product).WaitAsync(token), ct);
            if (cached is not null) return cached;
        }
        catch (Exception problem) when (problem is RedisException or TimeoutException or TimeoutRejectedException or BrokenCircuitException) { return await store.PriceAsync(product, ct); }

        var price = await store.PriceAsync(product, ct);
        // Nobody waits for the cache to be filled.
        if (price is not null) _ = cache.SetAsync(product, price.Value).ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted);
        return price;
    }
}
