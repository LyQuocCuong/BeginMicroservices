using ShopFlow.FlashSale;
using ShopFlow.FlashSale.Desks;

namespace ShopFlow.Lab14.Tests;

public sealed class T6_ReconcileTests(Infrastructure infrastructure) : SaleTest(infrastructure)
{
    [Fact]
    public async Task A_phone_lost_between_two_steps_is_found_again()
    {
        var (dead, alive) = (await ReplicaAsync(DeskKind.RedisTwoSteps), await ReplicaAsync(DeskKind.RedisTwoSteps));
        await alive.OpenAsync(10);
        dead.Stop.At(SaleStep.AfterDecrement);
        await dead.Stop.ArrivedAsync(dead.BuyAsync(1));
        var state = await alive.StateAsync();
        (state.RedisStock, state.Purchases).ShouldBe((9, 0));   // nobody will ever pay for this phone

        var report = await alive.ReconcileAsync();

        report.StoredLate.ShouldBe(1);
        state = await alive.StateAsync();
        (state.RedisStock, state.Stock, state.Purchases).ShouldBe((9, 9, 1));
    }

    [Fact]
    public async Task After_Redis_lost_everything_the_sale_goes_on_with_what_is_left()
    {
        var shop = await ReplicaAsync(DeskKind.RedisLua);
        await shop.OpenAsync(10);
        for (var customer = 1; customer <= 4; customer++) await shop.BuyAsync(customer);
        await shop.Handover.DrainAsync(Ct);
        await shop.Redis.KeyDeleteAsync(shop.Keys.All);

        var report = await shop.ReconcileAsync();

        (report.ForgottenByRedis, report.RedisStockBefore, report.StockAfter).ShouldBe((4, (int?)null, 6));
        (await shop.BuyAsync(1)).ShouldBe(BuyOutcome.AlreadyBought);
        var outcomes = await Task.WhenAll(Enumerable.Range(5, 20).Select(i => shop.BuyAsync(i)));
        outcomes.Count(o => o == BuyOutcome.Reserved).ShouldBe(6);
        await shop.Handover.DrainAsync(Ct);
        (await shop.StateAsync()).Purchases.ShouldBe(10);
    }

    /// <summary>What a restart with an old copy looks like: the last sales are missing in Redis, and it sells the same phones again.</summary>
    [Fact]
    public async Task Promises_without_a_phone_are_reported_and_not_stored()
    {
        var shop = await ReplicaAsync(DeskKind.RedisLua);
        await shop.OpenAsync(2);
        await shop.BuyAsync(1);
        await shop.BuyAsync(2);
        await shop.Handover.DrainAsync(Ct);
        await shop.Redis.SetAddAsync(shop.Keys.Buyers, 3);

        var report = await shop.ReconcileAsync();

        report.Overpromised.ShouldBe([3L]);
        (await shop.StateAsync()).Purchases.ShouldBe(2);
    }

    [Fact]
    public async Task Nobody_buys_while_the_two_sides_are_compared()
    {
        var (office, shop) = (await ReplicaAsync(DeskKind.RedisLua), await ReplicaAsync(DeskKind.RedisLua));
        await office.OpenAsync(10);
        await shop.BuyAsync(1);
        office.Stop.At(SaleStep.BeforeStore);
        var reconcile = office.ReconcileAsync();
        await office.Stop.ArrivedAsync(reconcile);
        (await shop.BuyAsync(2)).ShouldBe(BuyOutcome.Closed);

        office.Stop.Go();
        await reconcile;
        (await shop.BuyAsync(2)).ShouldBe(BuyOutcome.Reserved);
        (await shop.StateAsync()).RedisStock.ShouldBe(8);
    }

    [Fact]
    public async Task A_lock_counter_that_started_again_is_moved_forward()
    {
        var shop = await ReplicaAsync(DeskKind.RedisLock);
        await shop.OpenAsync(10);
        await shop.BuyAsync(1);
        await shop.BuyAsync(2);
        await shop.Redis.KeyDeleteAsync(shop.Keys.Fence);
        (await shop.BuyAsync(3)).ShouldBe(BuyOutcome.Busy);     // token 1 again: safe, but nobody can buy

        await shop.ReconcileAsync();
        (await shop.BuyAsync(3)).ShouldBe(BuyOutcome.Sold);
    }
}
