using System.Text;
using Confluent.Kafka;
using Npgsql;
using ShopFlow.Cdc;
using ShopFlow.Ordering;

namespace ShopFlow.Lab11.Tests;

/// <summary>connectors/outbox.json against a real Debezium. Rows are written by hand, so these tests only need the connector file.</summary>
public sealed class OutboxConnectorTests(CdcFixture lab) : CdcTest(lab)
{
    [Fact]
    public async Task An_outbox_row_becomes_the_event_of_orders_v1()
    {
        await StartOutboxAsync();
        var e = await AddAsync("SO-1", 1);

        var record = Read(OrdersTopic, 1).ShouldHaveSingleItem();
        record.Message.Key.ShouldBe("SO-1");
        OrderEvent.FromJson(record.Message.Value).ShouldBe(e);
        Header(record, "id").ShouldBe(e.EventId.ToString());
        Header(record, "type").ShouldBe("OrderPlaced");
        record.Message.Timestamp.UnixTimestampMs.ShouldBe(e.OccurredAt.ToUnixTimeMilliseconds());
    }

    [Fact]
    public async Task Events_of_one_order_stay_in_order_and_in_the_partition_that_dotnet_would_choose()
    {
        await StartOutboxAsync();
        foreach (var sequence in Enumerable.Range(1, 10))
            foreach (var order in new[] { "SO-1", "SO-2", "SO-3", "SO-4" }) await AddAsync(order, sequence);
        var records = Read(OrdersTopic, 40);

        using var dotnet = new ProducerBuilder<string, string>(Topics.Producer(Lab.Kafka)).Build();
        foreach (var order in records.GroupBy(r => r.Message.Key))
        {
            order.Select(r => OrderEvent.FromJson(r.Message.Value).Sequence).ShouldBe(Enumerable.Range(1, 10));
            var ours = await dotnet.ProduceAsync(OrdersTopic, new Message<string, string> { Key = order.Key, Value = "{}" }, Ct);
            order.Select(r => r.Partition).Distinct().ShouldBe([ours.Partition]);
        }
    }

    [Fact]
    public async Task Events_written_before_the_first_start_are_sent_and_already_published_ones_are_not()
    {
        await AddAsync("SO-1", 1);
        await RunAsync("UPDATE ordering.outbox SET published_at = now()");          // the polling relay did this one
        var waiting = await AddAsync("SO-2", 1);
        await StartOutboxAsync();
        var later = await AddAsync("SO-3", 1);

        Read(OrdersTopic, 2).Select(r => OrderEvent.FromJson(r.Message.Value).EventId).ShouldBe([waiting.EventId, later.EventId], ignoreOrder: true);
    }

    [Fact]
    public async Task Events_written_while_the_connector_is_stopped_arrive_after_it_resumes()
    {
        var connector = await StartOutboxAsync();
        await AddAsync("SO-1", 1);
        Read(OrdersTopic, 1);
        await Connect.StopAsync(connector, Ct);
        await AddAsync("SO-2", 1);
        await AddAsync("SO-3", 1);
        await Connect.ResumeAsync(connector, Ct);

        Read(OrdersTopic, 3).Select(r => r.Message.Key).Distinct().ShouldBe(["SO-1", "SO-2", "SO-3"], ignoreOrder: true);
    }

    [Fact]
    public async Task Housekeeping_on_the_table_is_not_an_event()
    {
        await StartOutboxAsync();
        await AddAsync("SO-1", 1);
        await RunAsync("UPDATE ordering.outbox SET published_at = now()");
        await RunAsync("DELETE FROM ordering.outbox");
        await AddAsync("SO-2", 1);                                                  // when this one is here, everything before it was handled

        Read(OrdersTopic, 2).Select(r => r.Message.Key).ShouldBe(["SO-1", "SO-2"], ignoreOrder: true);
    }

    [Fact]
    public async Task A_quiet_outbox_does_not_hold_back_the_WAL_of_a_busy_database()
    {
        await StartOutboxAsync();
        await AddAsync("SO-1", 1);
        Read(OrdersTopic, 1);
        await RunAsync("CREATE TABLE stock_count AS SELECT n, repeat('x', 400) AS note FROM generate_series(1, 5000) n");
        var written = (string)(await new NpgsqlCommand("SELECT pg_current_wal_lsn()::text", await Db.OpenConnectionAsync(Ct)).ExecuteScalarAsync(Ct))!;

        // No outbox row comes any more: only the heartbeat can confirm a position after the stock count.
        await UntilAsync(async () => await NumberAsync($"SELECT count(*) FROM pg_replication_slots WHERE slot_name = '{Slot}' AND confirmed_flush_lsn > '{written}'") == 1,
            "the slot moves past the changes of other tables");
    }

    [Fact]
    public async Task The_cdc_login_can_read_the_outbox_and_nothing_else()
    {
        await using var cdc = NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder(Db.ConnectionString) { Username = "cdc", Password = "cdc-demo" });
        (await NumberAsync("SELECT count(*) FROM ordering.outbox", cdc)).ShouldBe(0);
        (await Should.ThrowAsync<PostgresException>(() => NumberAsync("SELECT count(*) FROM ordering.orders", cdc))).SqlState.ShouldBe(PostgresErrorCodes.InsufficientPrivilege);
    }

    private static string Header(ConsumeResult<string, string> record, string name) => Encoding.UTF8.GetString(record.Message.Headers.GetLastBytes(name));

    private async Task<OrderEvent> AddAsync(string order, int sequence)
    {
        var now = DateTimeOffset.UtcNow;
        var e = new OrderEvent(Guid.CreateVersion7(), order, sequence, OrderEventType.OrderPlaced, "VN", 150_000, now.AddTicks(-(now.Ticks % 10)));
        await using var command = Db.CreateCommand("""
            INSERT INTO ordering.outbox (id, aggregatetype, aggregateid, type, payload, occurred_at) VALUES ($1, 'orders', $2, 'OrderPlaced', $3::jsonb, $4 AT TIME ZONE 'utc')
            """);
        foreach (var value in new object[] { e.EventId, e.OrderId, e.ToJson(), e.OccurredAt }) command.Parameters.AddWithValue(value);
        await command.ExecuteNonQueryAsync(Ct);
        return e;
    }
}
