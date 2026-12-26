using ShopFlow.Catalog;

namespace ShopFlow.Lab13.Tests;

public sealed class T3_InvalidationTests(Infrastructure infrastructure) : CatalogTest(infrastructure)
{
    [Fact]
    public async Task The_replica_that_changes_the_price_shows_it_at_once_on_every_page()
    {
        var replica = await ReplicaAsync(level: 3);
        await replica.PriceAsync(7);
        await replica.Store.GetCategoryAsync(7, 0, Ct);

        await replica.Prices.ChangeAsync(7, 99_000, Ct);

        (await replica.PriceAsync(7)).ShouldBe(99_000);
        (await replica.Store.GetCategoryAsync(7, 0, Ct))!.Items.Single(p => p.Id == 7).Price.ShouldBe(99_000);
    }

    [Fact]
    public async Task Every_replica_hears_about_the_change()
    {
        var replicas = await ReplicasAsync(3, level: 3);
        foreach (var replica in replicas) await replica.PriceAsync(7);

        await replicas[0].Prices.ChangeAsync(7, 99_000, Ct);

        foreach (var replica in replicas)
            await EventuallyAsync(async () => await replica.PriceAsync(7) == 99_000, "the new price on every replica (the clock stands still, so no TTL helped)");
    }

    [Fact]
    public async Task Only_the_changed_product_is_loaded_again()
    {
        var replica = await ReplicaAsync(level: 3);
        await replica.PriceAsync(7);
        await replica.PriceAsync(8);

        await replica.Prices.ChangeAsync(7, 99_000, Ct);

        await replica.PriceAsync(8);
        replica.PageQueries.ShouldBe(2);
    }

    /// <summary>
    /// The trap: RemoveByTagAsync deletes nothing in Redis, it writes "older than now is invalid" next to the page. The other replica read
    /// that note once and never again. So after its memory has expired it takes the OLD page out of Redis and believes it.
    /// </summary>
    [Fact]
    public async Task Without_the_message_a_short_local_TTL_does_not_save_the_other_replica()
    {
        var replicas = await ReplicasAsync(2, level: 3, s => s.Broadcast = false);
        await replicas[0].PriceAsync(7);
        await EventuallyAsync(() => replicas[0].IsInRedisAsync("product:7"), "the page is in Redis");
        await replicas[1].PriceAsync(7);

        await replicas[0].Prices.ChangeAsync(7, 99_000, Ct);

        (await replicas[1].PriceAsync(7)).ShouldBe(107_000);
        Clock.Advance(TimeSpan.FromSeconds(10));                  // memory (5 s) is over, Redis (60 s) is not
        (await replicas[1].PriceAsync(7)).ShouldBe(107_000);
        Clock.Advance(TimeSpan.FromSeconds(75));                  // now Redis is over as well
        (await replicas[1].PriceAsync(7)).ShouldBe(99_000);
    }

    /// <summary>What no invalidation can prevent: the query read the old price before the change and is stored after it. Only the TTL ends this.</summary>
    [Fact]
    public async Task A_query_that_was_already_running_can_store_the_old_page_after_the_invalidation()
    {
        var replica = await ReplicaAsync(level: 3);
        var query = new Query<ProductPage>(() => new(7, "old price", 7, 107_000, 0, []));
        var visit = replica.Cache.GetAsync("product:7", "product:7", query.RunAsync, Ct).AsTask();
        await EventuallyAsync(() => Task.FromResult(query.Started == 1), "the query is running");

        await replica.Prices.ChangeAsync(7, 99_000, Ct);
        query.Finish();
        await visit;

        (await replica.PriceAsync(7)).ShouldBe(107_000);
        Clock.Advance(TimeSpan.FromSeconds(75));
        (await replica.PriceAsync(7)).ShouldBe(99_000);
    }

    [Fact]
    public async Task A_price_can_be_changed_while_Redis_is_down()
    {
        var replica = await ReplicaAsync(level: 4);
        await replica.PriceAsync(7);
        Proxy.Cut();

        (await replica.Prices.ChangeAsync(7, 99_000, Ct)).ShouldBeTrue();
        (await replica.PriceAsync(7)).ShouldBe(99_000);
    }
}
