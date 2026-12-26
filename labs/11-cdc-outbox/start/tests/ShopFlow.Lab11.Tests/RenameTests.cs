using ShopFlow.Analytics;
using ShopFlow.Cdc;
using ShopFlow.Ordering;

namespace ShopFlow.Lab11.Tests;

/// <summary>Break 2: CDC on the orders table itself makes every private column a public contract.</summary>
public sealed class RenameTests(CdcFixture lab) : CdcTest(lab)
{
    [Fact]
    public async Task Renaming_a_private_column_breaks_the_reader_of_the_table_but_not_the_reader_of_events()
    {
        await RunAsync("GRANT SELECT ON ordering.orders TO cdc; CREATE PUBLICATION raw_orders_pub FOR TABLE ordering.orders");
        var raw = ConnectClient.Load("raw-orders");
        (raw["database.dbname"], raw["slot.name"], raw["topic.prefix"]) = (Id, $"{Id}_raw", $"{Id}raw");
        await Topics.CreateAsync(Lab.Kafka, $"{Id}raw.ordering.orders");
        await StartAsync($"{Id}-raw", raw);
        await UntilAsync(async () => await NumberAsync($"SELECT count(*) FROM pg_replication_slots WHERE slot_name = '{Id}_raw' AND active") == 1, "the raw connector reads its slot");
        await StartOutboxAsync();

        await Orders.PlaceAsync("SO-1", "an", "VN", 100_000, Ct);
        await RunAsync("ALTER TABLE ordering.orders RENAME COLUMN total_amount TO amount");
        await new OrderStore(Db) { AmountColumn = "amount" }.PlaceAsync("SO-2", "an", "VN", 200_000, Ct);

        // Two orders can be in two partitions, so there is no order between them: choose by order id, not by time.
        var changes = Read($"{Id}raw.ordering.orders", 2).Select(r => r.Message.Value).ToList();
        var (before, after) = (changes.Single(c => c.Contains("\"SO-1\"")), changes.Single(c => c.Contains("\"SO-2\"")));
        RawOrderReader.Strict(before).ShouldBe(100_000);
        Should.Throw<KeyNotFoundException>(() => RawOrderReader.Strict(after));   // stops: annoying, but somebody notices
        RawOrderReader.Tolerant(after).ShouldBe(0);                               // a sale of 200,000 became 0, without any error

        Read(OrdersTopic, 2).Select(r => OrderEvent.FromJson(r.Message.Value).Amount).Sum().ShouldBe(300_000);
    }
}
