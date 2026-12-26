using System.Globalization;
using Confluent.Kafka;
using Confluent.Kafka.Admin;

namespace ShopFlow.Streaming;

/// <summary>Same names as in Lab 09. The dead-letter topic belongs to one group: another team may read the same event without trouble.</summary>
public static class OrdersTopic
{
    public const string Name = "orders.v1";
    public const int Partitions = 6;

    public static string DeadLettersOf(string topic, string group) => $"{topic}.{group}.dlq";

    /// <summary>Creates the topics that do not exist yet. The dead-letter topic keeps its events longer than the main topic: people need time.</summary>
    public static async Task CreateAsync(IAdminClient admin, string topic, string? group = null, int partitions = Partitions)
    {
        List<TopicSpecification> topics = [Specification(topic, days: 30)];
        if (group is not null) topics.Add(Specification(DeadLettersOf(topic, group), days: 90));
        try { await admin.CreateTopicsAsync(topics); }
        catch (CreateTopicsException e) when (e.Results.All(r => r.Error.Code is ErrorCode.TopicAlreadyExists or ErrorCode.NoError)) { }
        foreach (var name in topics.Select(t => t.Name))
            while (admin.GetMetadata(name, TimeSpan.FromSeconds(10)).Topics[0].Partitions.Count(p => p.Leader >= 0) == 0) await Task.Delay(50);

        TopicSpecification Specification(string name, int days) => new()
        {
            Name = name, NumPartitions = partitions, ReplicationFactor = 1,
            Configs = new() { ["retention.ms"] = ((long)TimeSpan.FromDays(days).TotalMilliseconds).ToString(CultureInfo.InvariantCulture) },
        };
    }
}

/// <param name="Next">The next event this group will read.</param>
/// <param name="End">Where the next event will be written.</param>
public sealed record PartitionLag(int Partition, long Next, long End)
{
    public long Lag => End - Next;
}

public static class GroupOffsets
{
    /// <summary>
    /// Lag = events written minus events done, per partition (Lab 09). The committed offsets come from a consumer that never joins the group:
    /// in Confluent.Kafka 2.16.0 admin.ListConsumerGroupOffsetsAsync can end the whole process while a new broker creates its first group.
    /// </summary>
    public static async Task<IReadOnlyList<PartitionLag>> LagAsync(this IAdminClient admin, string bootstrapServers, string group, string topic)
    {
        var count = admin.GetMetadata(topic, TimeSpan.FromSeconds(10)).Topics[0].Partitions.Count;
        List<TopicPartition> partitions = [.. Enumerable.Range(0, count).Select(p => new TopicPartition(topic, p))];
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
            using var reader = new ConsumerBuilder<Ignore, Ignore>(new ConsumerConfig { BootstrapServers = bootstrapServers, GroupId = group })
                .SetLogHandler((_, _) => { }).Build();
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
