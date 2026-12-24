using ShopFlow.Shop;

namespace ShopFlow.Lab02.Tests;

[Collection(OneAtATime.Name)]
public sealed class StockStoreTests(PostgresFixture postgres) : ShopTest(postgres)
{
    private const string Sku = "SKU-000001";

    [Fact]
    public async Task The_same_order_twice_takes_the_stock_once()
    {
        var order = Guid.NewGuid();
        var before = (await Old.GetAsync(Sku, Ct))!.Reserved;

        (await Old.ReserveAsync(order, Sku, 5, Ct)).Outcome.ShouldBe(ReserveOutcome.Reserved);
        (await Old.ReserveAsync(order, Sku, 5, Ct)).Outcome.ShouldBe(ReserveOutcome.AlreadyReserved);

        (await Old.GetAsync(Sku, Ct))!.Reserved.ShouldBe(before + 5);
    }

    [Fact]
    public async Task Nobody_can_reserve_more_than_there_is()
    {
        (await Old.ReserveAsync(Guid.NewGuid(), Sku, 1_000_000, Ct)).Outcome.ShouldBe(ReserveOutcome.OutOfStock);
        (await Old.ReserveAsync(Guid.NewGuid(), "UNICORN", 1, Ct)).Outcome.ShouldBe(ReserveOutcome.UnknownSku);
        (await Old.TotalsAsync(Ct)).InvariantHolds.ShouldBeTrue();
    }

    [Fact]
    public async Task A_released_order_cannot_come_back_to_life()
    {
        var order = Guid.NewGuid();
        await Old.ReserveAsync(order, Sku, 5, Ct);
        await Old.ReleaseAsync(order, Sku, Ct);

        (await Old.ReleaseAsync(order, Sku, Ct)).ShouldBeNull();
        (await Old.ReserveAsync(order, Sku, 5, Ct)).Outcome.ShouldBe(ReserveOutcome.Released);
        (await Old.TotalsAsync(Ct)).InvariantHolds.ShouldBeTrue();
    }

    [Fact]
    public async Task More_refused_and_repeated_orders_than_connections_do_not_block_each_other()
    {
        // A request that holds a connection and asks the same pool for a second one blocks as soon as enough others do the same.
        await using var small = new Databases(Server, poolSize: 4);
        var inventory = Inventory.Create(small);
        var order = Guid.NewGuid();
        await inventory.ReserveAsync(order, Sku, 1, Ct);

        var calls = Enumerable.Range(0, 60).Select(i => (i % 3) switch
        {
            0 => inventory.ReserveAsync(Guid.NewGuid(), Sku, 1_000_000, Ct),
            1 => inventory.ReserveAsync(Guid.NewGuid(), "UNICORN", 1, Ct),
            _ => inventory.ReserveAsync(order, Sku, 1, Ct),
        }).ToArray();
        var outcomes = await Task.WhenAll(calls).WaitAsync(TimeSpan.FromSeconds(5), Ct);

        outcomes.Count(o => o == ReserveOutcome.OutOfStock).ShouldBe(20);
        outcomes.Count(o => o == ReserveOutcome.UnknownSku).ShouldBe(20);
        outcomes.Count(o => o == ReserveOutcome.AlreadyReserved).ShouldBe(20);
    }

    [Fact]
    public async Task A_late_copy_never_overwrites_a_newer_row()
    {
        await New.ApplyAsync([new StockRow(Sku, 100, 9, Version: 9)], [], Ct);

        await New.ApplyAsync([new StockRow(Sku, 100, 3, Version: 3)], [], Ct);   // e.g. a backfill page read a second ago

        (await New.GetAsync(Sku, Ct))!.ShouldBe(new StockRow(Sku, 100, 9, 9));
    }

    [Fact]
    public async Task A_late_copy_never_revives_a_released_reservation()
    {
        var order = Guid.NewGuid();
        await New.ApplyAsync([], [new ReservationRow(order, Sku, 2, Released: true)], Ct);

        await New.ApplyAsync([], [new ReservationRow(order, Sku, 2, Released: false)], Ct);

        (await New.GetReservationsAsync([order], Ct)).Single().Released.ShouldBeTrue();
    }
}
