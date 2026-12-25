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
    /// <summary>Lag = events written minus events done, per partition (Lab 09).</summary>
    public static async Task<IReadOnlyList<PartitionLag>> LagAsync(this IAdminClient admin, string group, string topic)
    {
        var count = admin.GetMetadata(topic, TimeSpan.FromSeconds(10)).Topics[0].Partitions.Count;
        List<TopicPartition> partitions = [.. Enumerable.Range(0, count).Select(p => new TopicPartition(topic, p))];
        var start = await OffsetsAsync(OffsetSpec.Earliest());
        var end = await OffsetsAsync(OffsetSpec.Latest());
        var committed = (await admin.ListConsumerGroupOffsetsAsync([new ConsumerGroupTopicPartitions(group, partitions)]))[0]
            .Partitions.ToDictionary(p => p.TopicPartition, p => p.Offset);
        return [.. partitions.Select(p => new PartitionLag(
            p.Partition.Value, committed.TryGetValue(p, out var o) && o != Offset.Unset ? Math.Max(o.Value, start[p]) : start[p], end[p]))];

        async Task<Dictionary<TopicPartition, long>> OffsetsAsync(OffsetSpec spec) =>
            (await admin.ListOffsetsAsync(partitions.Select(p => new TopicPartitionOffsetSpec { TopicPartition = p, OffsetSpec = spec })))
                .ResultInfos.ToDictionary(r => r.TopicPartitionOffsetError.TopicPartition, r => r.TopicPartitionOffsetError.Offset.Value);
    }
}
