using System.Diagnostics;
using ShopFlow.Gateway;

namespace ShopFlow.Lab06.Tests;

/// <summary>The counter is not worth more than the shop: without Redis the gateway goes on with local limits.</summary>
[Collection(RedisTests.Name)]
public sealed class RedisDownTests(RedisFixture redis) : IAsyncLifetime
{
    private readonly string _prefix = $"{Guid.NewGuid():N}:";
    private LocalShop _shop = null!;

    public async ValueTask InitializeAsync() => _shop = await LocalShop.StartAsync();
    public ValueTask DisposeAsync() => _shop.DisposeAsync();

    [Fact]
    public async Task A_gateway_starts_and_limits_when_Redis_cannot_be_reached()
    {
        // Port 1 of this machine: nobody listens there.
        var gateways = await _shop.AddGatewaysAsync(1, LimitStore.Redis, "--RateLimiting:Redis", "127.0.0.1:1", "--RateLimiting:Replicas", "3");

        (await _shop.AcceptedAsync(gateways, 30)).ShouldBe(3);   // 9 permits / 3 replicas
    }

    [Fact]
    public async Task When_Redis_hangs_requests_go_on_with_a_third_of_the_limit_per_replica_and_recover_afterwards()
    {
        string[] settings = [.. redis.Settings(_prefix), "--RateLimiting:RedisDeadlineMs", "200", "--RateLimiting:RedisRetryMs", "100"];
        var gateways = await _shop.AddGatewaysAsync(3, LimitStore.Redis, settings);

        // Paused, not stopped: the connection stays open and nothing answers. This is the case that hurts.
        await redis.Container.PauseAsync(LocalShop.Ct);
        try
        {
            var clock = Stopwatch.StartNew();
            (await _shop.AcceptedAsync(gateways, 90)).ShouldBe(9);   // 3 per replica
            clock.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(5));   // the client library alone would wait 5 s
        }
        finally { await redis.Container.UnpauseAsync(LocalShop.Ct); }

        await WaitUntilAsync(async () =>
        {
            await _shop.AcceptedAsync(gateways, 3, LocalShop.Globex);
            return await redis.Database.KeyExistsAsync(_prefix + "globex");
        });
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        var clock = Stopwatch.StartNew();
        while (!await condition())
        {
            clock.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(30), "the gateways never went back to Redis");
            await Task.Delay(50, LocalShop.Ct);
        }
    }
}
