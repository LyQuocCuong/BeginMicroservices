using ShopFlow.FlashSale;
using ShopFlow.FlashSale.Desks;

namespace ShopFlow.Lab14.Tests;

/// <summary>Green from the start: the baseline, its failure, and what is given.</summary>
public sealed class InfrastructureTests(Infrastructure infrastructure) : SaleTest(infrastructure)
{
    [Fact]
    public async Task One_customer_buys_one_phone()
    {
        var shop = await ReplicaAsync(DeskKind.Naive);
        await shop.OpenAsync(2);

        (await shop.BuyAsync(1)).ShouldBe(BuyOutcome.Sold);
        (await shop.BuyAsync(1)).ShouldBe(BuyOutcome.AlreadyBought);
        (await shop.BuyAsync(2)).ShouldBe(BuyOutcome.Sold);
        (await shop.BuyAsync(3)).ShouldBe(BuyOutcome.SoldOut);
    }

    [Fact]
    public async Task The_code_of_the_last_sale_sells_one_phone_twice()
    {
        var (first, second) = (await ReplicaAsync(DeskKind.Naive), await ReplicaAsync(DeskKind.Naive));
        await first.OpenAsync(1);

        first.Stop.At(SaleStep.BeforeWrite);
        var slow = first.BuyAsync(1);
        await first.Stop.ArrivedAsync(slow);                   // customer 1 has read "1 left"
        (await second.BuyAsync(2)).ShouldBe(BuyOutcome.Sold);
        first.Stop.Go();
        (await slow).ShouldBe(BuyOutcome.Sold);

        var state = await first.StateAsync();
        state.Purchases.ShouldBe(2);
        state.Oversold.ShouldBe(1);
        state.Stock.ShouldBe(0);                               // and the stock looks perfectly fine
    }

    [Fact]
    public async Task One_statement_that_calculates_in_the_database_does_not_oversell()
    {
        Replica[] shops = [await ReplicaAsync(DeskKind.Conditional), await ReplicaAsync(DeskKind.Conditional)];
        var outcomes = await RushAsync(10, Enumerable.Range(0, 200).Select(i => 1L + i / 2), shops);

        outcomes.Count(o => o == BuyOutcome.Sold).ShouldBe(10);
        var state = await shops[0].StateAsync();
        (state.Purchases, state.Stock).ShouldBe((10, 0));
    }

    [Fact]
    public async Task Storing_the_same_purchase_twice_takes_one_phone()
    {
        var shop = await ReplicaAsync(DeskKind.RedisLua);
        await shop.OpenAsync(10);
        (await shop.Get<SaleDatabase>().StorePurchasesAsync([1, 2, 2], Ct)).ShouldBe(2);
        (await shop.Get<SaleDatabase>().StorePurchasesAsync([2, 3], Ct)).ShouldBe(1);
        (await shop.StateAsync()).Stock.ShouldBe(7);
    }
}
