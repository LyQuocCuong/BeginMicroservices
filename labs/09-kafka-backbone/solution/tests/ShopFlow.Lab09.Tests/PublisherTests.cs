using Confluent.Kafka;
using Confluent.Kafka.Admin;
using ShopFlow.Streaming;

namespace ShopFlow.Lab09.Tests;

public sealed class PublisherTests(KafkaFixture kafka) : KafkaTest(kafka)
{
    [Fact]
    public async Task Creating_the_topic_twice_is_fine_and_keeps_30_days()
    {
        (await OrdersTopic.CreateAsync(Admin, Topic, partitions: 4, replicas: 1, minInSync: 1)).ShouldBeFalse();

        var resource = new ConfigResource { Type = ResourceType.Topic, Name = Topic };
        var config = (await Admin.DescribeConfigsAsync([resource]))[0].Entries;
        config["retention.ms"].Value.ShouldBe("2592000000");
    }

    [Fact]
    public void An_event_survives_the_trip_through_bytes()
    {
        var e = Sample(1)[0];
        OrderEvent.FromBytes(e.ToBytes()).ShouldBe(e);
    }

    [Fact]
    public void The_publisher_waits_for_all_replicas_and_retries_without_duplicates()
    {
        // Proven for real by the broker drill. One broker cannot show it: with a single replica Kafka does not enforce min.insync.replicas = 2.
        var settings = OrderPublisher.Settings("unused");

        settings.Acks.ShouldBe(Acks.All);
        settings.EnableIdempotence.ShouldBe(true);
    }

    [Fact]
    public async Task Java_and_dotnet_producers_put_the_same_order_in_the_same_partition()
    {
        var orders = Sample(20).Where(e => e.Sequence == 1).ToArray();
        var ours = await PublishAsync(orders, key: e => e.OrderId);

        var javaTopic = Topic + "-java";
        await CreateTopicAsync(javaTopic, partitions: 4);
        var lines = string.Join("\\n", orders.Select(o => $"{o.OrderId}=x"));
        await Kafka.ToolAsync($"printf '{lines}\\n' | ./kafka-console-producer.sh --bootstrap-server localhost:9093 --topic {javaTopic} "
            + "--reader-property parse.key=true --reader-property key.separator==", Ct);

        var theirs = ReadAll(javaTopic, 4, orders.Length).ToDictionary(r => r.Message.Key, r => r.Partition.Value);
        ours.ShouldBe(orders.Select(o => theirs[o.OrderId]));
    }

    [Fact]
    public async Task All_events_of_one_order_are_in_one_partition()
    {
        var events = Sample(200);
        var partitions = await PublishAsync(events);

        events.Zip(partitions).GroupBy(p => p.First.OrderId, p => p.Second).ShouldAllBe(order => order.Distinct().Count() == 1);
        Hottest(partitions).ShouldBeLessThan(0.4);      // and the work is spread over the four partitions
    }

    [Fact]
    public async Task Break_and_fix_a_country_key_makes_one_partition_hot()
    {
        var events = Sample(1_000);

        var byCountry = await PublishAsync(events, key: e => e.Country);
        var byOrder = await PublishAsync(events, key: e => e.OrderId);

        Hottest(byCountry).ShouldBeGreaterThan(0.65);   // Vietnam alone is 70% of the orders
        Hottest(byOrder).ShouldBeLessThan(0.35);        // 25% would be perfect with 4 partitions
    }

    [Fact]
    public async Task Break_and_fix_more_partitions_split_an_order_and_break_its_sequence()
    {
        var events = Sample(200);
        var before = await PublishAsync(events.Where(e => e.Type != OrderEventType.OrderShipped), key: e => e.OrderId);

        await Admin.CreatePartitionsAsync([new PartitionsSpecification { Topic = Topic, IncreaseTo = 8 }]);
        await OrdersTopic.UntilVisibleAsync(Admin, Topic, partitions: 8);
        var after = await PublishAsync(events.Where(e => e.Type == OrderEventType.OrderShipped), key: e => e.OrderId);

        // The first 200 events are the OrderPlaced ones, in the same order of orders.
        after.Zip(before).Count(p => p.First != p.Second).ShouldBeGreaterThan(50);

        // A consumer that is faster on the new partitions sees "shipped" before "placed".
        var store = NewStore();
        store.Save([.. ReadAll(Topic, 8, events.Length).OrderByDescending(r => r.Partition.Value).Select(r => OrderEvent.FromBytes(r.Message.Value))]);
        store.Report().OutOfOrder.ShouldBeGreaterThan(50);
    }

    /// <summary>The share of the partition with the most events.</summary>
    private static double Hottest(int[] partitions) => partitions.CountBy(p => p).Max(p => p.Value) / (double)partitions.Length;

    /// <summary>Reads without a group: we choose the partitions and commit nothing.</summary>
    private List<ConsumeResult<string, byte[]>> ReadAll(string topic, int partitions, int count)
    {
        var config = new ConsumerConfig { BootstrapServers = Kafka.Servers, GroupId = "unused", EnableAutoCommit = false };
        using var consumer = new ConsumerBuilder<string, byte[]>(config).Build();
        consumer.Assign(Enumerable.Range(0, partitions).Select(p => new TopicPartitionOffset(topic, p, Offset.Beginning)));
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        limit.CancelAfter(TimeSpan.FromSeconds(30));
        return [.. Enumerable.Range(0, count).Select(_ => consumer.Consume(limit.Token))];
    }
}
