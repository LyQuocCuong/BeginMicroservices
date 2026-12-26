using ShopFlow.Catalog;

namespace ShopFlow.Lab13.Tests;

/// <summary>Green from the beginning: the catalog and the cache-aside of today.</summary>
public sealed class InfrastructureTests(Infrastructure infrastructure) : CatalogTest(infrastructure)
{
    [Fact]
    public async Task Without_a_cache_every_visit_is_a_query()
    {
        var replica = await ReplicaAsync(level: 0);
        for (var i = 0; i < 3; i++) (await replica.PriceAsync(7)).ShouldBe(107_000);
        replica.PageQueries.ShouldBe(3);
    }

    [Fact]
    public async Task The_page_knows_what_was_bought_together()
    {
        var page = await (await ReplicaAsync(level: 0)).Store.GetProductAsync(7, Ct);
        page.ShouldNotBeNull().BoughtTogether.ShouldNotBeEmpty();
        page.BoughtTogether.ShouldNotContain(7);
    }

    [Fact]
    public async Task Cache_aside_shares_a_page_between_replicas_through_Redis()
    {
        var replicas = await ReplicasAsync(2, level: 1);
        await replicas[0].PriceAsync(7);
        (await replicas[1].PriceAsync(7)).ShouldBe(107_000);
        replicas.Sum(r => r.PageQueries).ShouldBe(1);
    }

    [Fact]
    public async Task Cache_aside_removes_the_product_page_but_misses_the_category_page()
    {
        var replica = await ReplicaAsync(level: 1);
        await replica.PriceAsync(7);
        await replica.Store.GetCategoryAsync(7, 0, Ct);

        (await replica.Prices.ChangeAsync(7, 99_000, Ct)).ShouldBeTrue();

        (await replica.PriceAsync(7)).ShouldBe(99_000);
        var category = await replica.Store.GetCategoryAsync(7, 0, Ct);
        category!.Items.Single(p => p.Id == 7).Price.ShouldBe(107_000);   // nobody knew the key of the list
    }

    [Fact]
    public async Task Stampede_everybody_who_misses_at_the_same_time_asks_the_database()
    {
        var replica = await ReplicaAsync(level: 1);
        var query = new Query<ProductPage>(() => null);
        var visits = Enumerable.Range(0, 50).Select(_ => replica.Cache.GetAsync("hot", "hot", query.RunAsync, Ct).AsTask()).ToArray();

        await EventuallyAsync(() => Task.FromResult(query.Started == 50), "50 queries for one page");
        query.Finish();
        await Task.WhenAll(visits);
    }

    [Fact]
    public async Task An_unknown_product_has_no_price_to_change()
    {
        var replica = await ReplicaAsync(level: 1);
        (await replica.Prices.ChangeAsync(999, 1, Ct)).ShouldBeFalse();
        (await replica.Checkout.PlaceAsync(new(Guid.NewGuid(), 999, 1, 1, 1), Ct)).Outcome.ShouldBe(CheckoutOutcome.UnknownProduct);
    }
}
