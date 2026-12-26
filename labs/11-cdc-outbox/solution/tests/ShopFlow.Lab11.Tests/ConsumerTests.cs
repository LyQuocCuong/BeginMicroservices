using ShopFlow.Analytics;
using ShopFlow.Cdc;
using ShopFlow.Ordering;

namespace ShopFlow.Lab11.Tests;

/// <summary>At-least-once: the same event may come again, so the consumer must notice.</summary>
public sealed class ConsumerTests(CdcFixture lab) : CdcTest(lab)
{
    private SalesStore Sales => new(Db);

    public override async ValueTask InitializeAsync()
    {
        await base.InitializeAsync();
        await Sales.CreateAsync(Ct);
    }

    [Fact]
    public async Task New_events_are_added_up()
    {
        (await Sales.SaveAsync([Event("SO-1", 100), Event("SO-2", 50)], Ct)).ShouldBe(2);
        (await Sales.SaveAsync([Event("SO-3", 25)], Ct)).ShouldBe(1);
        (await Sales.TotalAsync(Ct)).ShouldBe((3, 175));
    }

    [Fact]
    public async Task The_same_event_counts_once_within_a_batch_and_across_batches()
    {
        var (first, second) = (Event("SO-1", 100), Event("SO-2", 50));
        (await Sales.SaveAsync([first, first], Ct)).ShouldBe(1);
        (await Sales.SaveAsync([first, second], Ct)).ShouldBe(1);
        (await Sales.TotalAsync(Ct)).ShouldBe((2, 150));
    }

    [Fact]
    public async Task A_second_snapshot_sends_everything_again_and_the_total_stays_right()
    {
        var connector = await StartOutboxAsync();
        foreach (var n in Enumerable.Range(1, 5)) await AddAsync(Event($"SO-{n}", 100));
        await Sales.SaveAsync([.. Read(OrdersTopic, 5).Select(r => OrderEvent.FromJson(r.Message.Value))], Ct);

        await Connect.StopAsync(connector, Ct);
        await Connect.ForgetPositionAsync(connector, Ct);                           // somebody "just resets" the connector
        await RunAsync($"SELECT pg_drop_replication_slot('{Slot}')");
        await Connect.ResumeAsync(connector, Ct);

        var all = Read(OrdersTopic, 10).Select(r => OrderEvent.FromJson(r.Message.Value)).ToList();
        (await Sales.SaveAsync(all, Ct)).ShouldBe(0);
        (await Sales.TotalAsync(Ct)).ShouldBe((5, 500));
    }

    private static OrderEvent Event(string order, decimal amount) => new(Guid.CreateVersion7(), order, 1, OrderEventType.OrderPlaced, "VN", amount, DateTimeOffset.UtcNow);

    private async Task AddAsync(OrderEvent e)
    {
        await using var command = Db.CreateCommand(
            "INSERT INTO ordering.outbox (id, aggregatetype, aggregateid, type, payload, occurred_at) VALUES ($1, 'orders', $2, 'OrderPlaced', $3::jsonb, now() AT TIME ZONE 'utc')");
        foreach (var value in new object[] { e.EventId, e.OrderId, e.ToJson() }) command.Parameters.AddWithValue(value);
        await command.ExecuteNonQueryAsync(Ct);
    }
}
