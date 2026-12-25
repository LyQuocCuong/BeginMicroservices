using MongoDB.Driver;
using ShopFlow.ReadModels;

namespace ShopFlow.Lab12.Tests;

/// <summary>From the topic to both stores, building v2 next to v1, swapping, and deleting a person everywhere.</summary>
public class GenerationTests(Backends backends) : ReadModelTest(backends)
{
    private static readonly TimeSpan NoPatience = TimeSpan.Zero;

    [Fact]
    public async Task The_first_generation_goes_live_by_itself_and_reads_the_topic_from_the_start()
    {
        await PublishAsync(await EventsAsync(Some.Order("SO-1"), Some.Order("SO-2", customer: 2)));
        await FeedAsync("v1");

        (await Models.Switch.LiveAsync(Ct)).ShouldBe("v1");
        (await Models.Store("v1").ListAsync(new HistoryFilter(), ct: Ct)).Total.ShouldBe(2);
        (await Models.Index("v1").SearchAsync("0900000002", ct: Ct)).Single().OrderId.ShouldBe("SO-2");
    }

    [Fact]
    public async Task A_crash_between_MongoDB_and_Elasticsearch_is_repaired_by_the_repeated_batch()
    {
        var events = await EventsAsync(Some.Order("SO-1"));
        await PublishAsync(events);
        await Models.CreateAsync("v1", Ct);
        await Models.Store("v1").SaveAsync(events, Ct);     // ... and here the process died: no index, no commit

        await FeedAsync("v1");

        (await Models.Index("v1").SearchAsync("0900000001", ct: Ct)).Single().OrderId.ShouldBe("SO-1");
    }

    [Fact]
    public async Task V2_is_built_next_to_v1_and_goes_live_only_when_both_are_the_same()
    {
        await PublishAsync(await EventsAsync(Some.Order("SO-1"), Some.Order("SO-2", customer: 2)));
        await FeedAsync("v1");
        await FeedAsync("v2");
        (await Models.Index("v1").SearchAsync("nguyen", ct: Ct)).ShouldBeEmpty();           // the alias still says v1

        (await Models.Switch.SwitchAsync("v2", patience: NoPatience, ct: Ct)).Same.ShouldBeTrue();

        (await Models.Switch.LiveAsync(Ct)).ShouldBe("v2");
        (await Models.Index("v1").SearchAsync("nguyen", ct: Ct)).Single().OrderId.ShouldBe("SO-1");

        (await Models.Switch.SwitchAsync("v1", patience: NoPatience, ct: Ct)).Same.ShouldBeTrue();      // and back
        (await Models.Switch.LiveAsync(Ct)).ShouldBe("v1");
        (await Models.Index("v1").SearchAsync("nguyen", ct: Ct)).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_generation_with_missing_or_different_orders_is_refused()
    {
        var events = await EventsAsync(Some.Order("SO-1"), Some.Order("SO-2"), Some.Order("SO-3"));
        await SaveAsync("v1", events);
        await SaveAsync("v2", [.. events.Where(e => e.OrderId != "SO-1" && e is not { OrderId: "SO-3", Sequence: 3 })]);

        var comparison = await Models.Switch.SwitchAsync("v2", patience: NoPatience, ct: Ct);

        comparison.ShouldBe(new Comparison(Checked: 3, Missing: 1, Extra: 0, Different: 1, Example: "SO-1"));
        (await Models.Switch.LiveAsync(Ct)).ShouldBe("v1");
        await Models.Switch.SwitchAsync("v2", force: true, NoPatience, Ct);
        (await Models.Switch.LiveAsync(Ct)).ShouldBe("v2");
    }

    [Fact]
    public async Task Searches_never_fail_while_the_alias_moves()
    {
        var events = await EventsAsync(Some.Order("SO-1"));
        await SaveAsync("v1", events);
        await SaveAsync("v2", events);

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var searches = Task.Run(async () =>
        {
            var done = 0;
            for (; !stop.IsCancellationRequested; done++) (await Models.Index("v1").SearchAsync("0900000001", ct: Ct)).Count.ShouldBe(1);   // never 0, never 2
            return done;
        }, Ct);
        foreach (var to in Enumerable.Range(0, 20).Select(i => i % 2 == 0 ? "v2" : "v1")) await Models.Switch.SwitchAsync(to, patience: NoPatience, ct: Ct);
        await stop.CancelAsync();

        (await searches).ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task Erasing_a_customer_cleans_every_generation_and_a_rebuild_does_not_bring_the_data_back()
    {
        await PublishAsync(await EventsAsync(Some.Order("SO-1", customer: 1), Some.Order("SO-2", customer: 2)));
        await FeedAsync("v1");
        await FeedAsync("v2");

        var erasure = await Models.Eraser.EraseAsync("C-00001", Ct);

        erasure.ShouldBe(new Erasure(KeyDestroyed: true, Documents: 2));
        foreach (var generation in new[] { "v1", "v2" }) await ShouldBeErasedAsync(generation);

        await Models.DropAsync("v2", Ct);
        await FeedAsync("v2");                      // reads the same old events again, from the first one
        await ShouldBeErasedAsync("v2");
        (await Models.Switch.CompareAsync("v1", "v2", NoPatience, Ct)).Same.ShouldBeTrue();

        async Task ShouldBeErasedAsync(string generation)
        {
            var orders = (await Models.Store(generation).Orders.Find(FilterDefinition<OrderView>.Empty).SortBy(o => o.OrderId).ToListAsync(Ct));
            orders.Select(o => o.CustomerName).ShouldBe(["(erased)", "Trần Thị Ánh"], generation);
            orders[0].Amount.ShouldBe(110_000m);    // the order itself stays: accounting needs it
            orders[0].ToString().ShouldNotContain("0900000001");
            await Models.Index(generation).RefreshAsync(Ct);
            (await Models.Index(generation).SearchAsync("0900000001", throughAlias: false, ct: Ct)).ShouldBeEmpty(generation);
            (await Models.Index(generation).SearchAsync("0900000002", throughAlias: false, ct: Ct)).Count.ShouldBe(1, generation);
        }
    }
}
