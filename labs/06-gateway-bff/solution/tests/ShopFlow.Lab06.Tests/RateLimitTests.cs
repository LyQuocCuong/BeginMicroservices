using System.Net;
using ShopFlow.Gateway;

namespace ShopFlow.Lab06.Tests;

/// <summary>acme and globex may each send 9 requests per window (see LocalShop).</summary>
[Collection(RedisTests.Name)]
public sealed class RateLimitTests(RedisFixture redis) : IAsyncLifetime
{
    private readonly string _prefix = $"{Guid.NewGuid():N}:";
    private LocalShop _shop = null!;

    public async ValueTask InitializeAsync() => _shop = await LocalShop.StartAsync();
    public ValueTask DisposeAsync() => _shop.DisposeAsync();

    [Fact]
    public async Task One_gateway_counts_in_memory_and_stops_at_the_limit()
    {
        var gateways = await _shop.AddGatewaysAsync(1, LimitStore.Memory);

        (await _shop.AcceptedAsync(gateways, 30)).ShouldBe(9);
    }

    [Fact]
    public async Task A_noisy_client_does_not_use_up_the_permits_of_another()
    {
        var gateways = await _shop.AddGatewaysAsync(1, LimitStore.Memory);
        (await _shop.AcceptedAsync(gateways, 30)).ShouldBe(9);

        (await _shop.AcceptedAsync(gateways, 9, LocalShop.Globex)).ShouldBe(9);
    }

    [Fact]
    public async Task A_refused_client_is_told_when_to_come_back_in_memory()
    {
        await RefusalShouldBeClearAsync(LimitStore.Memory);
    }

    [Fact]
    public async Task Break_and_fix_three_gateways_with_counters_in_memory_let_three_times_the_limit_through()
    {
        var gateways = await _shop.AddGatewaysAsync(3, LimitStore.Memory);

        (await _shop.AcceptedAsync(gateways, 90)).ShouldBe(27);
    }

    [Fact]
    public async Task Three_gateways_with_one_counter_in_Redis_keep_the_limit()
    {
        var gateways = await _shop.AddGatewaysAsync(3, LimitStore.Redis, redis.Settings(_prefix));

        (await _shop.AcceptedAsync(gateways, 90)).ShouldBe(9);
        (await _shop.AcceptedAsync(gateways, 9, LocalShop.Globex)).ShouldBe(9);
    }

    [Fact]
    public async Task A_refused_client_is_told_when_to_come_back_with_Redis()
    {
        await RefusalShouldBeClearAsync(LimitStore.Redis);
    }

    [Fact]
    public async Task The_counter_in_Redis_always_has_an_expiry()
    {
        var gateways = await _shop.AddGatewaysAsync(1, LimitStore.Redis, redis.Settings(_prefix));

        await _shop.AcceptedAsync(gateways, 1);

        (await redis.Database.KeyTimeToLiveAsync(_prefix + "acme")).ShouldNotBeNull().ShouldBeInRange(TimeSpan.Zero, TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task A_counter_left_without_expiry_does_not_lock_the_client_out_forever()
    {
        // What a gateway leaves behind when it sends INCR and EXPIRE as two commands and dies in between.
        await redis.Database.StringSetAsync(_prefix + "acme", 1000);
        var gateways = await _shop.AddGatewaysAsync(1, LimitStore.Redis, redis.Settings(_prefix));

        (await _shop.AcceptedAsync(gateways, 1)).ShouldBe(0);

        (await redis.Database.KeyTimeToLiveAsync(_prefix + "acme")).ShouldNotBeNull();
    }

    private async Task RefusalShouldBeClearAsync(LimitStore store)
    {
        var gateways = await _shop.AddGatewaysAsync(1, store, redis.Settings(_prefix));
        await _shop.AcceptedAsync(gateways, 9);

        using var refused = await _shop.GetAsync($"{gateways[0]}/api/orders/1");

        refused.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        refused.Headers.RetryAfter.ShouldNotBeNull().Delta.ShouldNotBeNull().TotalSeconds.ShouldBeInRange(1, 60);
        refused.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
    }
}
