using ShopFlow.Ordering;

namespace ShopFlow.Lab11.Tests;

/// <summary>The write side, and the polling relay we start from.</summary>
public sealed class OutboxTests(CdcFixture lab) : CdcTest(lab)
{
    [Fact]
    public async Task Order_and_event_are_saved_together()
    {
        var placed = await Orders.PlaceAsync("SO-1", "an", "VN", 150_000, Ct);

        (await NumberAsync("SELECT count(*) FROM ordering.orders")).ShouldBe(1);
        (await NumberAsync($"SELECT count(*) FROM ordering.outbox WHERE id = '{placed.EventId}' AND aggregatetype = 'orders' AND aggregateid = 'SO-1' AND type = 'OrderPlaced'")).ShouldBe(1);
    }

    [Fact]
    public async Task No_event_when_the_order_is_rolled_back()
    {
        var store = new OrderStore(Db) { BeforeCommit = _ => throw new IOException("the process dies here") };
        await Should.ThrowAsync<IOException>(() => store.PlaceAsync("SO-1", "an", "VN", 150_000, Ct));

        (await NumberAsync("SELECT count(*) FROM ordering.orders")).ShouldBe(0);
        (await NumberAsync("SELECT count(*) FROM ordering.outbox")).ShouldBe(0);
    }

    [Fact]
    public async Task Polling_relay_sends_each_event_once_and_marks_it()
    {
        await AddRowsAsync(3);
        using var relay = new PollingRelay(Db, Lab.Kafka, OrdersTopic);

        (await relay.PublishOnceAsync(Ct)).ShouldBe(3);
        (await relay.PublishOnceAsync(Ct)).ShouldBe(0);
        Read(OrdersTopic, 3).Select(r => r.Message.Key).ShouldBe(["SO-1", "SO-2", "SO-3"], ignoreOrder: true);
    }

    [Fact]
    public async Task Polling_relay_that_dies_before_marking_sends_the_events_again()
    {
        await AddRowsAsync(2);
        using var relay = new PollingRelay(Db, Lab.Kafka, OrdersTopic) { DieBeforeMarking = true };
        await relay.PublishOnceAsync(Ct);
        relay.DieBeforeMarking = false;
        await relay.PublishOnceAsync(Ct);

        Read(OrdersTopic, 4).GroupBy(r => r.Message.Key).ShouldAllBe(order => order.Count() == 2);
    }

    /// <summary>Rows written by hand: these two tests are about the relay, not about OrderStore.</summary>
    private Task AddRowsAsync(int count) => RunAsync($$"""
        INSERT INTO ordering.outbox (id, aggregatetype, aggregateid, type, payload, occurred_at)
        SELECT gen_random_uuid(), 'orders', 'SO-' || n, 'OrderPlaced', '{}', now() AT TIME ZONE 'utc' FROM generate_series(1, {{count}}) n
        """);
}
