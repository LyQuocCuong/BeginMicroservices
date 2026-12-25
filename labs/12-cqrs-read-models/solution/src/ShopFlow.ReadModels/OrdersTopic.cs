using System.Globalization;
using Confluent.Kafka;
using Confluent.Kafka.Admin;

namespace ShopFlow.ReadModels;

public sealed record PartitionLag(int Partition, long Next, long End)
{
    public long Lag => End - Next;
}

/// <summary>Same conventions as Lab 09: 6 partitions, key = order id, murmur2.</summary>
public static class OrdersTopic
{
    public const string Name = "orders.v1";
    public const int Partitions = 6;

    /// <summary>
    /// Lab 09 keeps events for 30 days. A read model that is rebuilt from the topic needs ALL of them, so here they stay for ever.
    /// That is only acceptable because personal data in the events is encrypted (<see cref="PersonalDataVault"/>).
    /// </summary>
    public static async Task<bool> CreateAsync(IAdminClient admin, string name = Name, int partitions = Partitions, short replicas = 1)
    {
        var topic = new TopicSpecification
        {
            Name = name,
            NumPartitions = partitions,
            ReplicationFactor = replicas,
            Configs = new() { ["retention.ms"] = "-1", ["cleanup.policy"] = "delete" },
        };
        try
        {
            await admin.CreateTopicsAsync([topic]);
            while (admin.GetMetadata(name, TimeSpan.FromSeconds(10)).Topics[0].Partitions.Count(p => p.Leader >= 0) != partitions) await Task.Delay(50);
            return true;
        }
        catch (CreateTopicsException e) when (e.Results.All(r => r.Error.Code == ErrorCode.TopicAlreadyExists)) { return false; }
    }

    /// <summary>
    /// Events written minus events done, per partition. The committed offsets come from a consumer that never joins the group.
    /// The admin calls for it (ListConsumerGroups, ListConsumerGroupOffsets) are not safe in Confluent.Kafka 2.16.0: on a broker whose first
    /// group is just being created they end the whole process with an access violation, without an exception (seen on Windows, 2026-12-25).
    /// </summary>
    public static async Task<IReadOnlyList<PartitionLag>> LagAsync(IAdminClient admin, string bootstrapServers, string group, string topic)
    {
        var description = await admin.DescribeTopicsAsync(TopicCollection.OfTopicNames([topic]));
        List<TopicPartition> partitions = [.. description.TopicDescriptions[0].Partitions.Select(p => new TopicPartition(topic, p.Partition)).OrderBy(p => p.Partition.Value)];
        var start = await OffsetsAsync(OffsetSpec.Earliest());
        var end = await OffsetsAsync(OffsetSpec.Latest());
        var committed = (await CommittedAsync()).ToDictionary(p => p.TopicPartition, p => p.Offset);
        return [.. partitions.Select(p => new PartitionLag(
            p.Partition.Value, committed[p] != Offset.Unset ? Math.Max(committed[p].Value, start[p]) : start[p], end[p]))];

        async Task<Dictionary<TopicPartition, long>> OffsetsAsync(OffsetSpec spec) =>
            (await admin.ListOffsetsAsync(partitions.Select(p => new TopicPartitionOffsetSpec { TopicPartition = p, OffsetSpec = spec })))
                .ResultInfos.ToDictionary(r => r.TopicPartitionOffsetError.TopicPartition, r => r.TopicPartitionOffsetError.Offset.Value);

        async Task<List<TopicPartitionOffset>> CommittedAsync()
        {
            using var reader = new ConsumerBuilder<Ignore, Ignore>(new ConsumerConfig { BootstrapServers = bootstrapServers, GroupId = group }).SetLogHandler((_, _) => { }).Build();
            var giveUp = DateTime.UtcNow.AddSeconds(30);
            while (true)
            {
                try { return await Task.Run(() => reader.Committed(partitions, TimeSpan.FromSeconds(3))); }
                // A new broker needs a moment before it can answer for its first group.
                catch (KafkaException e) when (DateTime.UtcNow < giveUp && e.Error.Code is
                    ErrorCode.NotCoordinatorForGroup or ErrorCode.GroupLoadInProgress or ErrorCode.GroupCoordinatorNotAvailable or ErrorCode.Local_TimedOut)
                {
                    await Task.Delay(100);
                }
            }
        }
    }
}

/// <summary>Writes order events. The settings are explained in Lab 09.</summary>
public sealed class OrderPublisher(string bootstrapServers, string topic = OrdersTopic.Name) : IDisposable
{
    private readonly IProducer<string, byte[]> _producer = new ProducerBuilder<string, byte[]>(new ProducerConfig
    {
        BootstrapServers = bootstrapServers,
        Acks = Acks.All,
        EnableIdempotence = true,
        Partitioner = Partitioner.Murmur2Random,
        LingerMs = 5,
        CompressionType = CompressionType.Lz4,
    }).SetLogHandler((_, _) => { }).Build();

    public Task PublishAsync(OrderEvent e, CancellationToken ct = default) => _producer.ProduceAsync(topic, ToMessage(e), ct);

    /// <summary>For high volume. Throws when Kafka did not confirm every event.</summary>
    public int PublishAll(IEnumerable<OrderEvent> events)
    {
        var (sent, failed) = (0, 0);
        foreach (var e in events)
        {
            while (true)
            {
                try { _producer.Produce(topic, ToMessage(e), r => { if (r.Error.IsError) Interlocked.Increment(ref failed); }); break; }
                catch (ProduceException<string, byte[]> full) when (full.Error.Code == ErrorCode.Local_QueueFull) { _producer.Poll(TimeSpan.FromMilliseconds(50)); }
            }
            sent++;
        }
        _producer.Flush();
        return failed == 0 ? sent : throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture, $"{failed} of {sent} events were not stored"));
    }

    public void Dispose() => _producer.Dispose();

    private static Message<string, byte[]> ToMessage(OrderEvent e) =>
        new() { Key = e.OrderId, Value = e.ToBytes(), Timestamp = new Timestamp(e.OccurredAt) };
}
