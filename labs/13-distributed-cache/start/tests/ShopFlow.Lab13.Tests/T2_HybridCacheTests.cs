using ShopFlow.Catalog;

namespace ShopFlow.Lab13.Tests;

public sealed class T2_HybridCacheTests(Infrastructure infrastructure) : CatalogTest(infrastructure)
{
    private static readonly ProductPage Phone = new(1, "Phone", 1, 100, 0, []);

    [Fact]
    public async Task One_replica_sends_one_query_for_50_visitors()
    {
        var replica = await ReplicaAsync(level: 3);
        var query = new Query<ProductPage>(() => Phone);
        var visits = Enumerable.Range(0, 50).Select(_ => replica.Cache.GetAsync("hot", "hot", query.RunAsync, Ct).AsTask()).ToArray();
        await EventuallyAsync(() => Task.FromResult(query.Started > 0), "the first query");
        query.Finish();

        (await Task.WhenAll(visits)).ShouldAllBe(page => page!.Name == "Phone");
        query.Started.ShouldBe(1);
    }

    [Fact]
    public async Task Three_replicas_send_three_queries_they_do_not_know_about_each_other()
    {
        var replicas = await ReplicasAsync(3, level: 3);
        var query = new Query<ProductPage>(() => Phone);
        var visits = Enumerable.Range(0, 60).Select(i => replicas[i % 3].Cache.GetAsync("hot", "hot", query.RunAsync, Ct).AsTask()).ToArray();

        await EventuallyAsync(() => Task.FromResult(query.Started == 3), "one query per replica");
        query.Finish();
        await Task.WhenAll(visits);
        query.Started.ShouldBe(3);
    }

    [Fact]
    public async Task A_page_in_Redis_saves_the_query_on_the_other_replicas()
    {
        var replicas = await ReplicasAsync(3, level: 3);
        foreach (var replica in replicas)
        {
            (await replica.PriceAsync(7)).ShouldBe(107_000);
            await EventuallyAsync(async () => await replicas[0].IsInRedisAsync("product:7"), "HybridCache writes to Redis after it has answered");
        }
        replicas.Sum(r => r.PageQueries).ShouldBe(1);
    }

    [Fact]
    public async Task Memory_answers_without_Redis_until_the_local_time_is_over()
    {
        var replica = await ReplicaAsync(level: 3);
        await replica.PriceAsync(7);
        await EventuallyAsync(() => replica.IsInRedisAsync("product:7"), "the page is in Redis");
        await replica.DeleteFromRedisAsync("product:7");

        await replica.PriceAsync(7);
        replica.PageQueries.ShouldBe(1);

        Clock.Advance(TimeSpan.FromSeconds(6));   // LocalTtl is 5 seconds, Ttl is 60
        await replica.PriceAsync(7);
        replica.PageQueries.ShouldBe(2);
    }

    [Fact]
    public async Task A_product_that_does_not_exist_is_remembered_too()
    {
        var replica = await ReplicaAsync(level: 3);
        for (var i = 0; i < 5; i++) (await replica.Store.GetProductAsync(999, Ct)).ShouldBeNull();
        replica.PageQueries.ShouldBe(1);
    }

    [Fact]
    public async Task An_error_is_not_cached()
    {
        var replica = await ReplicaAsync(level: 3);
        await Should.ThrowAsync<TimeoutException>(async () =>
            await replica.Cache.GetAsync<ProductPage>("p", "p", _ => throw new TimeoutException(), Ct));
        (await replica.Cache.GetAsync("p", "p", _ => Task.FromResult<ProductPage?>(Phone), Ct)).ShouldBe(Phone);
    }
}
