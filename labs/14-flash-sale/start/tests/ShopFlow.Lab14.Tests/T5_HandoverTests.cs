using ShopFlow.FlashSale;
using ShopFlow.FlashSale.Desks;

namespace ShopFlow.Lab14.Tests;

public sealed class T5_HandoverTests(Infrastructure infrastructure) : SaleTest(infrastructure)
{
    private async Task<(Replica First, Replica Second)> TwoShopsWithThreeOrdersAsync()
    {
        var shops = (First: await ReplicaAsync(DeskKind.RedisLua), Second: await ReplicaAsync(DeskKind.RedisLua));
        await shops.First.OpenAsync(10);
        for (var customer = 1; customer <= 3; customer++) await shops.First.BuyAsync(customer);
        return shops;
    }

    [Fact]
    public async Task Purchases_reach_PostgreSQL_and_are_confirmed()
    {
        var (shop, _) = await TwoShopsWithThreeOrdersAsync();
        (await shop.StateAsync()).OnTheWay.ShouldBe(3);

        (await shop.Handover.MoveNewAsync(Ct)).ShouldBe(3);
        (await shop.Handover.MoveNewAsync(Ct)).ShouldBe(0);

        var state = await shop.StateAsync();
        (state.Purchases, state.Stock, state.OnTheWay).ShouldBe((3, 7, 0));
    }

    [Theory]
    [InlineData(SaleStep.BeforeStore, 0)]
    [InlineData(SaleStep.BeforeAck, 3)]
    public async Task Another_worker_finishes_the_work_of_a_dead_one(string diesAt, int storedByTheDeadOne)
    {
        var (dead, alive) = await TwoShopsWithThreeOrdersAsync();
        dead.Stop.At(diesAt);
        await dead.Stop.ArrivedAsync(dead.Handover.MoveNewAsync(Ct));   // never comes back
        var state = await alive.StateAsync();
        (state.Purchases, state.OnTheWay).ShouldBe((storedByTheDeadOne, 3));

        (await alive.Handover.MoveNewAsync(Ct)).ShouldBe(0);    // they are not new any more
        (await alive.Handover.MoveAbandonedAsync(TimeSpan.Zero, Ct)).ShouldBe(3);

        state = await alive.StateAsync();
        (state.Purchases, state.Stock, state.OnTheWay).ShouldBe((3, 7, 0));
    }

    [Fact]
    public async Task Fresh_messages_are_left_to_the_worker_who_has_them()
    {
        var (busy, other) = await TwoShopsWithThreeOrdersAsync();
        busy.Stop.At(SaleStep.BeforeStore);
        var work = busy.Handover.MoveNewAsync(Ct);
        await busy.Stop.ArrivedAsync(work);

        (await other.Handover.MoveAbandonedAsync(TimeSpan.FromMinutes(1), Ct)).ShouldBe(0);
        busy.Stop.Go();
        (await work).ShouldBe(3);
    }
}
