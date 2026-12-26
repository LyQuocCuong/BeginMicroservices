using ShopFlow.FlashSale;
using ShopFlow.FlashSale.Desks;

namespace ShopFlow.Lab14.Tests;

public sealed class T1_RowLockTests(Infrastructure infrastructure) : SaleTest(infrastructure)
{
    [Fact]
    public async Task Sells_exactly_what_is_there()
    {
        Replica[] shops = [await ReplicaAsync(DeskKind.RowLock), await ReplicaAsync(DeskKind.RowLock)];
        var outcomes = await RushAsync(10, Enumerable.Range(1, 200).Select(i => (long)i), shops);

        outcomes.Count(o => o == BuyOutcome.Sold).ShouldBe(10);
        outcomes.Count(o => o == BuyOutcome.SoldOut).ShouldBe(190);
        var state = await shops[0].StateAsync();
        (state.Purchases, state.Stock).ShouldBe((10, 0));
    }

    [Fact]
    public async Task The_second_customer_waits_until_the_first_one_is_done()
    {
        var (first, second) = (await ReplicaAsync(DeskKind.RowLock), await ReplicaAsync(DeskKind.RowLock));
        await first.OpenAsync(1);
        first.Stop.At(SaleStep.BeforeWrite);
        var slow = first.BuyAsync(1);
        await first.Stop.ArrivedAsync(slow);

        var waiting = second.BuyAsync(2);
        // PostgreSQL itself says that somebody is waiting for a lock: no guessing with a delay.
        while (await first.Get<SaleDatabase>().ScalarAsync<int>("SELECT count(*)::int FROM pg_stat_activity WHERE wait_event_type = 'Lock' AND query LIKE '%FOR UPDATE%'", Ct) == 0)
            waiting.IsCompleted.ShouldBeFalse();
        first.Stop.Go();

        (await slow).ShouldBe(BuyOutcome.Sold);
        (await waiting).ShouldBe(BuyOutcome.SoldOut);
    }

    [Fact]
    public async Task A_double_click_buys_one_phone()
    {
        Replica[] shops = [await ReplicaAsync(DeskKind.RowLock), await ReplicaAsync(DeskKind.RowLock)];
        var outcomes = await RushAsync(10, Enumerable.Repeat(7L, 20), shops);

        outcomes.Count(o => o == BuyOutcome.Sold).ShouldBe(1);
        outcomes.Count(o => o == BuyOutcome.AlreadyBought).ShouldBe(19);
        (await shops[0].StateAsync()).Stock.ShouldBe(9);
    }
}
