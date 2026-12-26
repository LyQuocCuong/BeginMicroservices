using ShopFlow.FlashSale;
using ShopFlow.FlashSale.Desks;

namespace ShopFlow.Lab14.Tests;

public sealed class T2_OptimisticTests(Infrastructure infrastructure) : SaleTest(infrastructure)
{
    [Fact]
    public async Task Never_sells_more_than_there_is()
    {
        Replica[] shops = [await ReplicaAsync(DeskKind.Optimistic), await ReplicaAsync(DeskKind.Optimistic)];
        var outcomes = await RushAsync(10, Enumerable.Range(1, 200).Select(i => (long)i), shops);

        var state = await shops[0].StateAsync();
        state.Purchases.ShouldBe(10);
        state.Stock.ShouldBe(0);
        outcomes.Count(o => o == BuyOutcome.Sold).ShouldBe(10);
    }

    [Fact]
    public async Task The_loser_of_a_race_reads_again_and_decides_again()
    {
        var (first, second) = (await ReplicaAsync(DeskKind.Optimistic), await ReplicaAsync(DeskKind.Optimistic));
        await first.OpenAsync(1);
        first.Stop.At(SaleStep.BeforeWrite);
        var slow = first.BuyAsync(1);
        await first.Stop.ArrivedAsync(slow);
        (await second.BuyAsync(2)).ShouldBe(BuyOutcome.Sold);
        first.Stop.Go();

        (await slow).ShouldBe(BuyOutcome.SoldOut);
        first.Get<SaleCounters>().Conflicts.ShouldBe(1);
        (await first.StateAsync()).Purchases.ShouldBe(1);
    }

    [Fact]
    public async Task Gives_up_after_the_last_attempt()
    {
        var (first, second) = (await ReplicaAsync(DeskKind.Optimistic, s => s.MaxAttempts = 1), await ReplicaAsync(DeskKind.Optimistic));
        await first.OpenAsync(10);
        first.Stop.At(SaleStep.BeforeWrite);
        var slow = first.BuyAsync(1);
        await first.Stop.ArrivedAsync(slow);
        await second.BuyAsync(2);
        first.Stop.Go();

        (await slow).ShouldBe(BuyOutcome.Busy);
        (await first.StateAsync()).Stock.ShouldBe(9);
    }
}
