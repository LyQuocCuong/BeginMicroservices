using Microsoft.Extensions.DependencyInjection;
using ShopFlow.Catalog;

namespace ShopFlow.Lab13.Tests;

public sealed class T6_DatabaseGateTests(Infrastructure infrastructure) : CatalogTest(infrastructure)
{
    private static DatabaseGate Gate(int level = 5) => new(new CatalogSettings { Level = level, MaxPageQueries = 4, MaxWaitingPageQueries = 6 },
        new CatalogMetrics(new ServiceCollection().AddMetrics().BuildServiceProvider().GetRequiredService<System.Diagnostics.Metrics.IMeterFactory>()));

    [Fact]
    public async Task Four_run_six_wait_the_rest_is_turned_away_at_once()
    {
        using var gate = Gate();
        var query = new Query<string>(() => "page");
        var calls = Enumerable.Range(0, 30).Select(_ => gate.RunAsync(query.RunAsync, Ct)).ToArray();

        query.Started.ShouldBe(4);
        calls.Count(c => c.IsFaulted && c.Exception!.InnerException is DatabaseBusyException).ShouldBe(20);

        query.Finish();
        (await Task.WhenAll(calls.Where(c => !c.IsFaulted))).Length.ShouldBe(10);
        query.Started.ShouldBe(10);
    }

    [Fact]
    public async Task A_failed_query_gives_its_place_back()
    {
        using var gate = Gate();
        for (var i = 0; i < 20; i++) await Should.ThrowAsync<TimeoutException>(() => gate.RunAsync<string>(_ => throw new TimeoutException(), Ct));
        (await gate.RunAsync(_ => Task.FromResult("page"), Ct)).ShouldBe("page");
    }

    [Fact]
    public void Below_level_5_there_is_no_gate()
    {
        using var gate = Gate(level: 4);
        var query = new Query<string>(() => "page");
        for (var i = 0; i < 30; i++) _ = gate.RunAsync(query.RunAsync, Ct);
        query.Started.ShouldBe(30);
        query.Finish();
    }

    [Fact]
    public async Task Checkout_works_while_the_pages_are_turned_away()
    {
        var replica = await ReplicaAsync(level: 5, s => { s.MaxPageQueries = 1; s.MaxWaitingPageQueries = 0; });
        var query = new Query<ProductPage>(() => null);
        var gate = replica.Gate;
        var running = gate.RunAsync(query.RunAsync, Ct);

        await Should.ThrowAsync<DatabaseBusyException>(async () => await replica.Store.GetProductAsync(7, Ct));
        (await replica.Checkout.PlaceAsync(new(Guid.NewGuid(), 7, 1, 1, 107_000), Ct)).Outcome.ShouldBe(CheckoutOutcome.Placed);

        query.Finish();
        await running;
    }
}
