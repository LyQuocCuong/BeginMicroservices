using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;

using Microsoft.Extensions.Time.Testing;
using Polly.CircuitBreaker;
using Polly.Timeout;
using ShopFlow.Catalog;
using ShopFlow.Catalog.Caching;

namespace ShopFlow.Lab13.Tests;

public sealed class T5_RedisGuardTests(Infrastructure infrastructure) : CatalogTest(infrastructure)
{
    private readonly FakeTimeProvider _time = new();
    private readonly HangingRedis _redis = new();

    private GuardedRedis Guard() => new(_redis, new CatalogSettings(), new CatalogMetrics(
        new ServiceCollection().AddMetrics().BuildServiceProvider().GetRequiredService<System.Diagnostics.Metrics.IMeterFactory>()), _time);

    /// <summary>The fake Redis never answers. If the guard does not give up either, the test fails after 10 real seconds instead of hanging.</summary>
    private static Task<byte[]?> AskAsync(GuardedRedis guard) => guard.GetAsync("key", Ct).WaitAsync(TimeSpan.FromSeconds(10), Ct);

    private async Task TimeOutAsync(GuardedRedis guard)
    {
        var call = AskAsync(guard);
        call.IsCompleted.ShouldBeFalse();
        _time.Advance(TimeSpan.FromMilliseconds(201));   // RedisTimeout is 200 ms
        await Should.ThrowAsync<TimeoutRejectedException>(() => call);
    }

    [Fact]
    public async Task A_silent_Redis_costs_200_ms_not_5_seconds() => await TimeOutAsync(Guard());

    [Fact]
    public async Task After_ten_failures_Redis_is_not_asked_any_more()
    {
        var guard = Guard();
        for (var i = 0; i < 10; i++) await TimeOutAsync(guard);

        await Should.ThrowAsync<BrokenCircuitException>(() => AskAsync(guard));
        _redis.Calls.ShouldBe(10);
    }

    [Fact]
    public async Task After_the_break_one_call_finds_out_whether_Redis_is_back()
    {
        var guard = Guard();
        for (var i = 0; i < 10; i++) await TimeOutAsync(guard);

        _redis.Healthy = true;
        _time.Advance(TimeSpan.FromSeconds(6));          // RedisBreak is 5 s
        (await AskAsync(guard)).ShouldBe([1]);
        (await AskAsync(guard)).ShouldBe([1]);
    }

    [Fact]
    public async Task The_shop_answers_from_the_database_when_Redis_is_gone()
    {
        var replica = await ReplicaAsync(level: 4);
        Proxy.Cut();
        for (var id = 1; id <= 20; id++) (await replica.PriceAsync(id)).ShouldBe(100_000 + id * 1000);
        replica.PageQueries.ShouldBe(20);
        replica.Metrics.Total("redis_failures").ShouldBeGreaterThan(0);
    }

    private sealed class HangingRedis : IDistributedCache
    {
        public bool Healthy { get; set; }
        public int Calls { get; private set; }

        public Task<byte[]?> GetAsync(string key, CancellationToken token = default)
        {
            Calls++;
            return Healthy ? Task.FromResult<byte[]?>([1]) : new TaskCompletionSource<byte[]?>().Task;   // ignores the token, like the real client
        }

        public Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions options, CancellationToken token = default) => GetAsync(key, token);
        public Task RefreshAsync(string key, CancellationToken token = default) => GetAsync(key, token);
        public Task RemoveAsync(string key, CancellationToken token = default) => GetAsync(key, token);
        public byte[]? Get(string key) => throw new NotSupportedException();
        public void Set(string key, byte[] value, DistributedCacheEntryOptions options) => throw new NotSupportedException();
        public void Refresh(string key) => throw new NotSupportedException();
        public void Remove(string key) => throw new NotSupportedException();
    }
}
