using Npgsql;
using ShopFlow.Cdc;
using Testcontainers.PostgreSql;

namespace ShopFlow.Lab11.Tests;

/// <summary>Break 1. This server forgives a slot only 16 MB, so the test does not have to fill a disk.</summary>
public sealed class SlotTests(CdcFixture lab) : CdcTest(lab)
{
    private PostgreSqlContainer _server = null!;
    private string ServerName => $"postgres-{Id}";

    protected override async Task<NpgsqlDataSource> OpenDatabaseAsync()
    {
        _server = Lab.Postgres(ServerName, "max_slot_wal_keep_size=16MB", "max_wal_size=32MB", "min_wal_size=32MB");
        await _server.StartAsync(Ct);
        return await CdcFixture.NewDatabaseAsync(_server, Id);
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _server.DisposeAsync();
    }

    [Fact]
    public async Task Monitor_sees_a_slot_that_nobody_reads()
    {
        var monitor = new SlotMonitor(Db);
        (await monitor.ReadAsync(Slot, Ct)).ShouldBeNull();

        await RunAsync($"SELECT pg_create_logical_replication_slot('{Slot}', 'pgoutput')");
        await WriteWalAsync(megabytes: 6);
        var slot = (await monitor.ReadAsync(Slot, Ct)).ShouldNotBeNull();
        slot.Active.ShouldBeFalse();
        slot.WalStatus.ShouldBe("reserved");
        slot.RetainedBytes.ShouldNotBeNull().ShouldBeGreaterThan(5 << 20);
        slot.SafeBytes.ShouldNotBeNull().ShouldBeGreaterThan(0);
        slot.InactiveFor.ShouldNotBeNull().ShouldBeGreaterThan(TimeSpan.Zero);
        SlotMonitor.Judge(slot, new SlotLimits(RetainedBytes: 1 << 20, TimeSpan.FromHours(1))).Health.ShouldBe(SlotHealth.Critical);

        await LoseSlotAsync();
        var lost = (await monitor.ReadAsync(Slot, Ct)).ShouldNotBeNull();
        lost.WalStatus.ShouldBe("lost");
        SlotMonitor.Judge(lost, SlotLimits.Default).Health.ShouldBe(SlotHealth.Critical);
    }

    [Fact]
    public async Task A_slot_that_still_works_is_never_dropped()
    {
        await RunAsync($"SELECT pg_create_logical_replication_slot('{Slot}', 'pgoutput')");
        await Should.ThrowAsync<InvalidOperationException>(() => new SlotMonitor(Db).DropLostAsync(Slot, Ct));
        (await NumberAsync("SELECT count(*) FROM pg_replication_slots")).ShouldBe(1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task After_a_lost_slot_only_events_that_are_still_in_the_table_come_back(bool rowsKept)
    {
        var connector = await StartOutboxAsync(config => config["database.hostname"] = ServerName);
        await AddRowAsync("SO-1");
        Read(OrdersTopic, 1);
        await Connect.StopAsync(connector, Ct);
        await AddRowAsync("SO-2");                                          // committed, but only the WAL knows that it was not sent
        if (!rowsKept) await RunAsync("DELETE FROM ordering.outbox");       // the "delete right after insert" way of cleaning
        await LoseSlotAsync();

        await Connect.ResumeAsync(connector, Ct);
        (await Connect.UntilFailedAsync(connector, Ct)).Error.ShouldNotBeNull().ShouldContain("invalidated");   // loud, and it stays that way
        await Connect.StopAsync(connector, Ct);
        await new SlotMonitor(Db).DropLostAsync(Slot, Ct);
        await Connect.ResumeAsync(connector, Ct);
        await UntilSlotIsReadAsync();
        await AddRowAsync("SO-3");

        // Kept: the snapshot sends the whole table again, so SO-1 comes twice. Deleted: SO-2 is an order that nobody will ever hear about.
        string[] expected = rowsKept ? ["SO-1", "SO-1", "SO-2", "SO-3"] : ["SO-1", "SO-3"];
        Read(OrdersTopic, expected.Length).Select(r => r.Message.Key).ShouldBe(expected, ignoreOrder: true);
    }

    private Task AddRowAsync(string order) => RunAsync($$"""
        INSERT INTO ordering.outbox (id, aggregatetype, aggregateid, type, payload, occurred_at) VALUES (gen_random_uuid(), 'orders', '{{order}}', 'OrderPlaced', '{}', now() AT TIME ZONE 'utc')
        """);

    /// <summary>Work of other tables. A slot keeps the WAL of the whole server, not only the part it is interested in.</summary>
    private Task WriteWalAsync(int megabytes) => RunAsync($"SELECT pg_logical_emit_message(true, 'filler', repeat('x', 1048576)) FROM generate_series(1, {megabytes})");

    private async Task LoseSlotAsync()
    {
        for (var i = 0; i < 20 && await NumberAsync($"SELECT count(*) FROM pg_replication_slots WHERE slot_name = '{Slot}' AND wal_status = 'lost'") == 0; i++)
        {
            await WriteWalAsync(megabytes: 20);
            await RunAsync("CHECKPOINT");                                   // the limit is enforced by the checkpoint
        }
    }
}

/// <summary>When does somebody have to get up at night?</summary>
public sealed class SlotJudgementTests
{
    [Theory]
    [InlineData(true, "reserved", 1, 0, SlotHealth.Healthy)]
    [InlineData(false, "reserved", 1, 1, SlotHealth.Healthy)]           // a short restart is no reason to wake anybody
    [InlineData(false, "reserved", 1, 10, SlotHealth.Warning)]
    [InlineData(true, "extended", 2000, 0, SlotHealth.Critical)]        // read, but too slowly: the disk does not care why
    [InlineData(false, "unreserved", 1, 1, SlotHealth.Critical)]
    [InlineData(false, "lost", null, 1, SlotHealth.Critical)]
    public void Judgement(bool active, string walStatus, int? retainedMb, int inactiveMinutes, SlotHealth expected) =>
        SlotMonitor.Judge(new SlotReport("s", active, walStatus, retainedMb is { } mb ? (long)mb << 20 : null, null, active ? null : TimeSpan.FromMinutes(inactiveMinutes)), SlotLimits.Default)
            .Health.ShouldBe(expected);

    [Fact]
    public void A_missing_slot_is_critical() => SlotMonitor.Judge(null, SlotLimits.Default).Health.ShouldBe(SlotHealth.Critical);
}
