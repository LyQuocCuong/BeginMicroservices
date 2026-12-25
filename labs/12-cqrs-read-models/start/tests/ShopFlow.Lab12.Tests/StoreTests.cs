using MongoDB.Driver;
using ShopFlow.ReadModels;

namespace ShopFlow.Lab12.Tests;

public class StoreTests(Backends backends) : ReadModelTest(backends)
{
    private OrderHistoryStore Store => Models.Store("v1");

    [Fact]
    public async Task One_document_answers_what_five_services_know()
    {
        await SaveAsync("v1", await EventsAsync(
            Some.Order("SO-1", customer: 1, day: 1), Some.Order("SO-2", customer: 2, day: 3), Some.Order("SO-3", customer: 3, day: 2),
            Some.Order("SO-4", method: "cod", day: 4), Some.Order("SO-5", carrier: "GHTK", day: 5)));

        var page = await Store.ListAsync(new HistoryFilter(PaymentMethod: "card", Carrier: "GHN", Sort: HistorySort.NewestShipped), take: 2, Ct);

        page.Total.ShouldBe(3);
        page.Orders.Select(o => o.OrderId).ShouldBe(["SO-2", "SO-3"]);
        (await Store.ListAsync(new HistoryFilter(CustomerId: "C-00001"), ct: Ct)).Orders.Select(o => o.OrderId).ShouldBe(["SO-5", "SO-4", "SO-1"]);
    }

    [Fact]
    public async Task A_repeated_batch_writes_nothing_but_still_returns_the_documents()
    {
        var events = await EventsAsync(Some.Order("SO-1"));
        await Store.SaveAsync(events, Ct);

        var again = await Store.SaveAsync(events, Ct);

        again.Single().Revision.ShouldBe(1);            // Elasticsearch may have missed it the first time, so it must be in the answer
        (await Store.GetAsync("SO-1", Ct))!.Revision.ShouldBe(1);
    }

    [Fact]
    public async Task Several_writers_of_one_order_lose_nothing()
    {
        // Must not happen with one consumer per partition, does happen for a moment during a rebalance.
        var events = await EventsAsync(Some.Order("SO-1"));
        await Task.WhenAll(events.Reverse().Select(e => Store.SaveAsync([e], Ct)));

        var view = (await Store.GetAsync("SO-1", Ct))!;
        (view.CustomerName, view.PaymentMethod, view.Carrier).ShouldBe(("Nguyễn Thị Ánh", "card", "GHN"));
        view.Revision.ShouldBe(3);
    }

    [Fact]
    public async Task An_order_with_a_missing_event_is_reported()
    {
        var events = await EventsAsync(Some.Order("SO-1"), Some.Order("SO-2"));
        await Store.SaveAsync([.. events.Where(e => e is not { OrderId: "SO-2", Type: OrderEventType.OrderPaid })], Ct);

        var gap = (await Store.GapsAsync(ct: Ct)).ShouldHaveSingleItem();
        gap.OrderId.ShouldBe("SO-2");
        gap.Version.ShouldBe(1);
        gap.Pending.Single().Sequence.ShouldBe(3);
    }

    [Fact]
    public async Task Read_your_own_write_waits_until_the_version_is_there()
    {
        var events = await EventsAsync(Some.Order("SO-1"));
        await Store.SaveAsync([events[0]], Ct);

        (await Store.WaitForAsync("SO-1", 1, TimeSpan.Zero, Ct)).ShouldBeTrue();        // already there: no waiting
        var waiting = Store.WaitForAsync("SO-1", 2, TimeSpan.FromSeconds(30), Ct);
        waiting.IsCompleted.ShouldBeFalse();
        await Store.SaveAsync([events[1]], Ct);
        (await waiting).ShouldBeTrue();
    }

    [Fact]
    public async Task Read_your_own_write_gives_up_and_says_so()
    {
        (await Store.WaitForAsync("SO-1", 1, TimeSpan.FromMilliseconds(100), Ct)).ShouldBeFalse();
    }
}
