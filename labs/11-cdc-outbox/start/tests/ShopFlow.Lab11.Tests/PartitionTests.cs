using ShopFlow.Ordering;

namespace ShopFlow.Lab11.Tests;

public sealed class PartitionTests(CdcFixture lab) : CdcTest(lab)
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    [Fact]
    public async Task Setup_creates_a_week_ahead()
    {
        (await new OutboxPartitions(Db).ListAsync(Ct)).ShouldBe(Enumerable.Range(0, 7).Select(Today.AddDays));
        await new OutboxPartitions(Db).CreateAsync(Today, 8, Ct);                   // the daily job: safe to repeat
        (await new OutboxPartitions(Db).ListAsync(Ct)).Count.ShouldBe(8);
    }

    [Fact]
    public async Task Old_days_are_dropped_and_new_events_still_arrive()
    {
        var partitions = new OutboxPartitions(Db);
        await partitions.CreateAsync(Today.AddDays(-3), 3, Ct);
        await StartOutboxAsync();

        (await partitions.DropBeforeAsync(Today.AddDays(-1), Slot, Ct)).ShouldBe([Today.AddDays(-3), Today.AddDays(-2)]);
        (await partitions.ListAsync(Ct))[0].ShouldBe(Today.AddDays(-1));
        await RunAsync("INSERT INTO ordering.outbox (id, aggregatetype, aggregateid, type, payload, occurred_at) VALUES (gen_random_uuid(), 'orders', 'SO-1', 'OrderPlaced', '{}', now() AT TIME ZONE 'utc')");
        Read(OrdersTopic, 1).ShouldHaveSingleItem().Message.Key.ShouldBe("SO-1");
    }

    [Fact]
    public async Task Nothing_is_dropped_while_the_connector_is_down()
    {
        var partitions = new OutboxPartitions(Db);
        await partitions.CreateAsync(Today.AddDays(-3), 3, Ct);
        await RunAsync($"SELECT pg_create_logical_replication_slot('{Slot}', 'pgoutput')");     // exists, but nobody reads it

        (await partitions.DropBeforeAsync(Today, Slot, Ct)).ShouldBeEmpty();
        (await partitions.ListAsync(Ct)).Count.ShouldBe(10);
    }
}
