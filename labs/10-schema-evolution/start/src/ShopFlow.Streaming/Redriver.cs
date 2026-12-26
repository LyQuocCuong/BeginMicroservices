using Confluent.Kafka;

namespace ShopFlow.Streaming;

/// <param name="StillBad">Went to the end of the dead-letter topic again.</param>
public sealed record RedriveResult(int Booked, int StillBad);

/// <summary>
/// After the bug is fixed: books the dead letters in their order and releases the parked orders.
/// Run it while the group is stopped, otherwise new events of an order could overtake its dead letters.
/// </summary>
public sealed class Redriver(ConsumerOptions options, IOrderReader reader, Ledger ledger, DeadLetters deadLetters)
{
    public async Task<RedriveResult> RunAsync(IAdminClient admin)
    {
        var group = (await admin.DescribeConsumerGroupsAsync([options.GroupId])).ConsumerGroupDescriptions[0];
        if (group.Members.Count > 0) throw new InvalidOperationException($"Group {options.GroupId} still has running consumers. Stop them first.");

        var topic = OrdersTopic.DeadLettersOf(options.Topic, options.GroupId);
        using var consumer = new ConsumerBuilder<string, byte[]>(new ConsumerConfig
        {
            BootstrapServers = options.BootstrapServers, GroupId = $"{options.GroupId}.redrive", EnableAutoCommit = false, AutoOffsetReset = AutoOffsetReset.Earliest,
        }).SetLogHandler((_, _) => { }).Build();

        // A fixed goal: what is in the topic now. Events that fail again are appended behind it.
        List<TopicPartitionOffset> from = [], to = [];
        foreach (var p in await admin.LagAsync(options.BootstrapServers, $"{options.GroupId}.redrive", topic))
        {
            from.Add(new TopicPartitionOffset(topic, p.Partition, p.Next));
            to.Add(new TopicPartitionOffset(topic, p.Partition, p.End));
        }
        var left = to.Sum(p => p.Offset.Value) - from.Sum(p => p.Offset.Value);
        if (left == 0) return new RedriveResult(0, 0);

        consumer.Assign(from);
        var (booked, stillBad) = (0, 0);
        HashSet<string> good = [], bad = [];
        while (left > 0)
        {
            var record = consumer.Consume(TimeSpan.FromSeconds(10)) ?? throw new TimeoutException($"No answer from {topic}");
            if (record.Offset >= to.Single(p => p.Partition == record.Partition).Offset) continue;
            left--;
            try
            {
                if (bad.Contains(record.Message.Key)) throw new PoisonException("An earlier event of this order is still bad");
                ledger.Book(reader.Read(record.Message.Value));
                good.Add(record.Message.Key);
                booked++;
            }
            catch (Exception e) when (!OrderConsumer.IsOutage(e))
            {
                bad.Add(record.Message.Key);
                deadLetters.SendAgain(record);
                stillBad++;
            }
        }
        consumer.Commit(to);
        foreach (var order in good.Except(bad)) ledger.Release(order);
        return new RedriveResult(booked, stillBad);
    }
}
