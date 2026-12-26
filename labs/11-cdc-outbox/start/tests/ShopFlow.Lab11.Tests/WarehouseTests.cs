using Microsoft.Extensions.Logging.Abstractions;
using ShopFlow.Cdc;
using ShopFlow.WarehouseAdapter;

namespace ShopFlow.Lab11.Tests;

/// <summary>The program whose code nobody can change: from its row to our event.</summary>
public sealed class ShipmentTranslatorTests
{
    [Fact]
    public void A_shipped_row_becomes_an_event_in_our_words()
    {
        var e = ShipmentTranslator.Translate(Change("S")).ShouldNotBeNull();
        (e.OrderId, e.DeliveryNumber, e.Type, e.Carrier).ShouldBe(("SO-1", 7, ShipmentEventType.ShipmentDispatched, "GHN"));
        e.OccurredAt.ShouldBe(new DateTimeOffset(2026, 12, 25, 9, 30, 0, TimeSpan.FromHours(7)));   // the old program writes local time
    }

    [Fact]
    public void The_same_row_gives_the_same_event_id()
    {
        var first = ShipmentTranslator.Translate(Change("S"))!;
        ShipmentTranslator.Translate(Change("S", op: "r"))!.EventId.ShouldBe(first.EventId);        // read again by a snapshot
        ShipmentTranslator.Translate(Change("R"))!.EventId.ShouldNotBe(first.EventId);
    }

    [Theory]
    [InlineData("N")]
    [InlineData("P")]
    [InlineData("X")]
    public void Internal_steps_of_the_warehouse_are_not_events(string status) => ShipmentTranslator.Translate(Change(status)).ShouldBeNull();

    [Fact]
    public void Deleted_rows_are_not_events()
    {
        ShipmentTranslator.Translate("""{ "op": "d", "before": { "dlv_no": 7 }, "after": null }""").ShouldBeNull();
        ShipmentTranslator.Translate(null).ShouldBeNull();
    }

    [Fact]
    public void A_table_that_changed_stops_the_translator()
    {
        Should.Throw<LegacyContractException>(() => ShipmentTranslator.Translate(Change("Q"))).Message.ShouldContain("'Q'");
        Should.Throw<LegacyContractException>(() => ShipmentTranslator.Translate(Change("S").Replace("ord_ref", "order_ref"))).Message.ShouldContain("ord_ref");
    }

    private static string Change(string status, string op = "u") => $$"""
        { "op": "{{op}}", "before": null, "source": { "table": "shp_dlv" },
          "after": { "dlv_no": 7, "ord_ref": "SO-1", "carr_cd": "G", "stat_cd": "{{status}}", "upd_ts": {{(new DateTime(2026, 12, 25, 9, 30, 0) - DateTime.UnixEpoch).Ticks / 10}} } }
        """;
}

/// <summary>The whole way: table, Debezium, adapter, shipments.v1.</summary>
public sealed class WarehouseTests(CdcFixture lab) : CdcTest(lab)
{
    [Fact]
    public async Task An_update_by_the_old_program_ends_up_as_an_event()
    {
        await RunAsync("DROP PUBLICATION outbox_pub");
        var legacy = new LegacyWarehouse(Db);
        await legacy.CreateAsync(Ct);
        var config = ConnectClient.Load("warehouse");
        (config["database.dbname"], config["slot.name"], config["topic.prefix"]) = (Id, Slot, Id);
        await StartAsync($"{Id}-warehouse", config);
        await UntilSlotIsReadAsync();
        await Topics.CreateAsync(Lab.Kafka, $"{Id}.shipments.v1");
        using var adapter = new AdapterWorker(new AdapterOptions(Lab.Kafka, $"{Id}.public.shp_dlv", $"{Id}.shipments.v1", $"{Id}-adapter"), NullLogger<AdapterWorker>.Instance);
        await adapter.StartAsync(Ct);

        await legacy.AddAsync(7, "SO-1", "G", Ct);
        await legacy.SetStatusAsync(7, 'P', Ct);
        await legacy.SetStatusAsync(7, 'S', Ct);

        var record = Read($"{Id}.shipments.v1", 1).ShouldHaveSingleItem();
        record.Message.Key.ShouldBe("SO-1");
        var e = ShipmentEvent.FromJson(record.Message.Value);
        e.Type.ShouldBe(ShipmentEventType.ShipmentDispatched);
        (DateTimeOffset.UtcNow - e.OccurredAt).Duration().ShouldBeLessThan(TimeSpan.FromMinutes(5));
        await adapter.StopAsync(Ct);
    }
}
