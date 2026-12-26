using ShopFlow.Catalog;
using ShopFlow.Catalog.Caching;

namespace ShopFlow.Lab13.Tests;

public sealed class T7_StalePagesTests(Infrastructure infrastructure) : CatalogTest(infrastructure)
{
    private static readonly TimeSpan PastTheTtl = TimeSpan.FromSeconds(75);   // Ttl is 60 s, 72 s at most with jitter
    private static ProductPage Page(string name) => new(1, name, 1, 100, 0, []);
    private static Func<CancellationToken, Task<ProductPage?>> Returns(string name) => _ => Task.FromResult<ProductPage?>(Page(name));

    [Fact]
    public async Task Nobody_waits_for_a_refresh_and_only_one_runs()
    {
        var replica = await ReplicaAsync(level: 6);
        await replica.Cache.GetAsync("p", "p", Returns("old"), Ct);
        Clock.Advance(PastTheTtl);

        var query = new Query<ProductPage>(() => Page("new"));
        for (var i = 0; i < 50; i++) (await replica.Cache.GetAsync("p", "p", query.RunAsync, Ct))!.Name.ShouldBe("old");
        await EventuallyAsync(() => Task.FromResult(query.Started == 1), "the refresh has started");

        query.Finish();
        await ((StalePages)replica.Cache).RefreshesAsync();
        (await replica.Cache.GetAsync("p", "p", Returns("unused"), Ct))!.Name.ShouldBe("new");
        query.Started.ShouldBe(1);
        replica.Metrics.Total("lookups_stale").ShouldBe(50);
    }

    [Fact]
    public async Task When_the_refresh_fails_the_old_page_stays()
    {
        var replica = await ReplicaAsync(level: 6);
        await replica.Cache.GetAsync("p", "p", Returns("old"), Ct);
        Clock.Advance(PastTheTtl);

        for (var i = 0; i < 3; i++)
        {
            (await replica.Cache.GetAsync<ProductPage>("p", "p", _ => throw new DatabaseBusyException(), Ct))!.Name.ShouldBe("old");
            await ((StalePages)replica.Cache).RefreshesAsync();
        }
        replica.Metrics.Total("refresh_failures").ShouldBe(3);
    }

    [Fact]
    public async Task The_second_replica_takes_the_new_page_from_Redis_instead_of_asking_the_database()
    {
        var replicas = await ReplicasAsync(2, level: 6);
        await replicas[0].Cache.GetAsync("p", "p", Returns("old"), Ct);
        await EventuallyAsync(() => replicas[0].IsInRedisAsync("p"), "the page is in Redis");
        await replicas[1].Cache.GetAsync("p", "p", Returns("unused"), Ct);
        Clock.Advance(PastTheTtl);

        await replicas[0].Cache.GetAsync("p", "p", Returns("new"), Ct);
        await ((StalePages)replicas[0].Cache).RefreshesAsync();
        await replicas[1].Cache.GetAsync("p", "p", Returns("a second query"), Ct);
        await ((StalePages)replicas[1].Cache).RefreshesAsync();

        (await replicas[1].Cache.GetAsync("p", "p", Returns("unused"), Ct))!.Name.ShouldBe("new");
    }

    [Fact]
    public async Task A_changed_price_is_not_served_stale()
    {
        var replicas = await ReplicasAsync(2, level: 6);
        foreach (var replica in replicas) await replica.PriceAsync(7);
        Clock.Advance(PastTheTtl);

        await replicas[0].Prices.ChangeAsync(7, 99_000, Ct);

        (await replicas[0].PriceAsync(7)).ShouldBe(99_000);
        await EventuallyAsync(async () => await replicas[1].PriceAsync(7) == 99_000, "the new price on the other replica");
    }

    /// <summary>Break and Fix in small: the page is no longer fresh, Redis is gone and the database gate is shut. Level 5 has nothing left to show.</summary>
    [Theory]
    [InlineData(5, false)]
    [InlineData(6, true)]
    public async Task Redis_dead_and_database_full(int level, bool pageIsShown)
    {
        var replica = await ReplicaAsync(level, s => { s.MaxPageQueries = 1; s.MaxWaitingPageQueries = 0; });
        await replica.PriceAsync(7);
        Clock.Advance(PastTheTtl);
        Proxy.Cut();
        var query = new Query<ProductPage>(() => null);
        var running = replica.Gate.RunAsync(query.RunAsync, Ct);

        if (pageIsShown) (await replica.PriceAsync(7)).ShouldBe(107_000);
        else await Should.ThrowAsync<DatabaseBusyException>(() => replica.PriceAsync(7));

        query.Finish();
        await running;
    }
}
