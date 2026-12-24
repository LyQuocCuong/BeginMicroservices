using Npgsql;
using ShopFlow.Shop;
using ShopFlow.Shop.Migration;

namespace ShopFlow.Lab02.Tests;

[Collection(OneAtATime.Name)]
public sealed class MigrationTests(PostgresFixture postgres) : ShopTest(postgres)
{
    private const string Sku = "SKU-000001";

    [Fact]
    public async Task Dual_write_keeps_a_copied_row_identical()
    {
        await MoveToAsync(Phase.DualWrite);
        await BackfillAsync();

        await OrderAsync(quantity: 3);

        (await New.GetAsync(Sku, Ct)).ShouldBe(await Old.GetAsync(Sku, Ct));
        (await Migrator.VerifyAsync(Ct)).Count.ShouldBe(0);
    }

    [Fact]
    public async Task Backfill_copies_everything_and_may_run_twice()
    {
        await MoveToAsync(Phase.DualWrite);

        var first = await BackfillAsync();
        await BackfillAsync();

        (first.Stock, first.Reservations).ShouldBe((40, 100));
        (await New.TotalsAsync(Ct)).ShouldBe(await Old.TotalsAsync(Ct));
    }

    [Fact]
    public async Task An_order_between_reading_and_writing_a_backfill_page_is_not_lost()
    {
        await MoveToAsync(Phase.DualWrite);

        var pages = 0;
        await BackfillAsync(betweenReadAndWrite: async () =>
        {
            if (++pages == 1) await OrderAsync();   // SKU-000001 is on page 1: the copy in memory is now out of date
        });

        (await Migrator.VerifyAsync(Ct)).Count.ShouldBe(0);
    }

    [Fact]
    public async Task A_failed_copy_does_not_fail_the_order_and_repair_closes_the_gap()
    {
        await MoveToAsync(Phase.DualWrite);
        await BackfillAsync();
        await RunAsync(Databases.New, "ALTER SCHEMA inventory RENAME TO broken");
        (await OrderAsync()).ShouldBe(ReserveOutcome.Reserved);
        await RunAsync(Databases.New, "ALTER SCHEMA broken RENAME TO inventory");

        Inventory.FailedCopies.ShouldBe(1);
        var difference = await Migrator.VerifyAsync(Ct);
        difference.Stock.ShouldBe([Sku]);
        difference.Reservations.Count.ShouldBe(1);
        (await Migrator.RepairAsync(difference, Ct)).Count.ShouldBe(0);
    }

    [Fact]
    public async Task Reads_do_not_move_before_the_backfill()
    {
        await MoveToAsync(Phase.DualWrite);

        var result = await Migrator.SwitchAsync(Phase.ReadNew, force: false, Ct);

        result.Switched.ShouldBeFalse();
        (await Migrator.PhaseAsync(Ct)).ShouldBe(Phase.DualWrite);
    }

    [Fact]
    public async Task Break_and_fix_forcing_the_reads_over_makes_products_disappear()
    {
        await MoveToAsync(Phase.DualWrite);

        await Migrator.SwitchAsync(Phase.ReadNew, force: true, Ct);

        (await Inventory.GetAsync("SKU-000002", Ct)).ShouldBeNull();
        (await Old.GetAsync("SKU-000002", Ct)).ShouldNotBeNull();
    }

    [Fact]
    public async Task Phases_move_one_step_at_a_time_and_NewOnly_is_final()
    {
        (await Migrator.SwitchAsync(Phase.NewPrimary, force: false, Ct)).Switched.ShouldBeFalse();
        await MoveToAsync(Phase.NewOnly);
        (await Migrator.SwitchAsync(Phase.NewPrimary, force: true, Ct)).Switched.ShouldBeFalse();
    }

    [Fact]
    public async Task A_switch_waits_for_the_writes_in_flight()
    {
        await MoveToAsync(Phase.DualWrite);
        await BackfillAsync();
        var gate = new PhaseGate(Databases.Gate);

        Task<SwitchResult> switching;
        await using (await gate.EnterAsync(Ct))   // a write that has read the phase and is still busy
        {
            switching = Migrator.SwitchAsync(Phase.ReadNew, force: false, Ct);
            (await Task.WhenAny(switching, Task.Delay(700, Ct))).ShouldNotBe(switching);
            (await gate.PeekAsync(Ct)).ShouldBe(Phase.DualWrite);
        }

        (await switching).Switched.ShouldBeTrue();
    }

    [Fact]
    public async Task Rolling_back_from_NewPrimary_loses_no_order()
    {
        await MoveToAsync(Phase.NewPrimary);
        await OrderAsync(quantity: 4);

        (await Migrator.SwitchAsync(Phase.ReadNew, force: false, Ct)).Switched.ShouldBeTrue();

        (await Old.GetAsync(Sku, Ct)).ShouldBe(await New.GetAsync(Sku, Ct));
    }

    [Fact]
    public async Task Customers_order_through_all_phases_without_an_error_or_a_lost_reservation()
    {
        using var closing = new CancellationTokenSource();
        var placed = 0;
        var customers = Enumerable.Range(0, 8).Select(_ => Task.Run(async () =>
        {
            while (!closing.IsCancellationRequested)
            {
                (await OrderAsync($"SKU-{Random.Shared.Next(1, 41):D6}")).ShouldBe(ReserveOutcome.Reserved);
                Interlocked.Increment(ref placed);
            }
        }, Ct)).ToArray();

        await MoveToAsync(Phase.NewPrimary);
        (await Migrator.SwitchAsync(Phase.ReadNew, force: false, Ct)).Switched.ShouldBeTrue();      // rollback drill
        (await Migrator.SwitchAsync(Phase.NewPrimary, force: false, Ct)).Switched.ShouldBeTrue();
        (await Migrator.SwitchAsync(Phase.NewOnly, force: false, Ct)).Switched.ShouldBeTrue();
        await closing.CancelAsync();
        await Task.WhenAll(customers);

        var totals = await New.TotalsAsync(Ct);
        totals.Reservations.ShouldBe(100 + placed);
        totals.InvariantHolds.ShouldBeTrue();
    }

    private static async Task RunAsync(NpgsqlDataSource db, string sql)
    {
        await using var command = db.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }
}
