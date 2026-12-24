using ShopFlow.Shop;
using ShopFlow.Shop.Migration;

namespace ShopFlow.Lab02.Tests;

[Collection(OneAtATime.Name)]
public sealed class OrdersAndReportTests(PostgresFixture postgres) : ShopTest(postgres)
{
    private StockReport Report => new(Databases.Old, Inventory);

    [Fact]
    public async Task When_the_order_cannot_be_saved_the_stock_is_given_back()
    {
        // The new database has no ordering schema: the INSERT fails after the reservation succeeded.
        var orders = new Orders(Databases.New, Inventory);
        var before = (await Old.GetAsync("SKU-000001", Ct))!.Reserved;

        await Should.ThrowAsync<Npgsql.PostgresException>(() => orders.PlaceAsync(new PlaceOrder(Guid.NewGuid(), "SKU-000001", 2), Ct));

        (await Old.GetAsync("SKU-000001", Ct))!.Reserved.ShouldBe(before);
    }

    [Fact]
    public async Task The_composed_report_says_the_same_as_the_join() =>
        (await Report.ComposedAsync(10, Ct)).ShouldBe(await Report.WithJoinAsync(10, Ct));

    [Fact]
    public async Task After_the_move_the_join_still_answers_but_with_old_numbers()
    {
        await MoveToAsync(Phase.NewOnly);
        await OrderAsync("SKU-000001", 500);   // enough to be the best seller

        var composed = (await Report.ComposedAsync(1, Ct)).Single();
        var joined = (await Report.WithJoinAsync(1, Ct)).Single();

        composed.Sku.ShouldBe("SKU-000001");
        composed.Reserved.ShouldBeGreaterThanOrEqualTo(500);
        joined.Reserved.ShouldBeLessThan(500);   // no error, no warning: just wrong
    }

    [Fact]
    public async Task A_product_Inventory_does_not_know_stays_in_the_report()
    {
        await MoveToAsync(Phase.DualWrite);
        await Migrator.SwitchAsync(Phase.ReadNew, force: true, Ct);   // Inventory knows nothing yet

        var lines = await Report.ComposedAsync(10, Ct);

        lines.Count.ShouldBe(10);
        lines.ShouldAllBe(l => l.Ordered > 0 && l.OnHand == 0);
    }
}
