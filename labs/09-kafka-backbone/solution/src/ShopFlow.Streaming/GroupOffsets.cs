using Confluent.Kafka;
using Confluent.Kafka.Admin;

namespace ShopFlow.Streaming;

/// <param name="Next">The next event this group will read.</param>
/// <param name="End">Where the next event will be written.</param>
public sealed record PartitionLag(int Partition, long Next, long End)
{
    public long Lag => End - Next;
}

/// <summary>Where consumer groups stand, and how to move one.</summary>
public sealed class GroupOffsets(IAdminClient admin, string bootstrapServers)
{
    /// <summary>Lag = events written minus events done, per partition.</summary>
    public async Task<IReadOnlyList<PartitionLag>> LagAsync(string group, string topic)
    {
        var partitions = await PartitionsAsync(topic);
        var start = await OffsetsAsync(partitions, OffsetSpec.Earliest());
        var end = await OffsetsAsync(partitions, OffsetSpec.Latest());
        var committed = await CommittedAsync(group, partitions);

        // No commit yet (Unset), or the committed event is already deleted by retention: the group will start at the oldest event.
        return [.. partitions.Select(p => new PartitionLag(
            p.Partition.Value,
            committed[p] != Offset.Unset ? Math.Max(committed[p].Value, start[p]) : start[p],
            end[p]))];
    }

    /// <summary>
    /// Moves a group back to the first event at or after <paramref name="from"/>, or to the oldest one when null.
    /// Kafka refuses while the group has running consumers.
    /// </summary>
    public async Task ResetAsync(string group, string topic, DateTimeOffset? from)
    {
        var partitions = await PartitionsAsync(topic);
        var spec = from is { } moment ? OffsetSpec.ForTimestamp(moment.ToUnixTimeMilliseconds()) : OffsetSpec.Earliest();
        var target = await OffsetsAsync(partitions, spec);
        var end = await OffsetsAsync(partitions, OffsetSpec.Latest());

        // Nothing that recent in a partition: Kafka answers -1. Go to its end, otherwise the group would read it from the start.
        List<TopicPartitionOffset> offsets = [.. partitions.Select(p => new TopicPartitionOffset(p, target[p] < 0 ? end[p] : target[p]))];
        try { await admin.AlterConsumerGroupOffsetsAsync([new ConsumerGroupTopicPartitionOffsets(group, offsets)]); }
        catch (AlterConsumerGroupOffsetsException e)
        {
            // The message of the exception itself says nothing; the reason is in the results, one per partition.
            var error = e.Results.SelectMany(r => r.Partitions).Select(p => p.Error).First(p => p.IsError);
            throw new InvalidOperationException(error.Code == ErrorCode.UnknownMemberId
                ? $"Group {group} still has running consumers. Stop them first." : $"Group {group}: {error.Reason}", e);
        }
    }

    private async Task<List<TopicPartition>> PartitionsAsync(string topic)
    {
        var description = await admin.DescribeTopicsAsync(TopicCollection.OfTopicNames([topic]));
        return [.. description.TopicDescriptions[0].Partitions.Select(p => new TopicPartition(topic, p.Partition)).OrderBy(p => p.Partition.Value)];
    }

    private async Task<Dictionary<TopicPartition, long>> OffsetsAsync(List<TopicPartition> partitions, OffsetSpec spec)
    {
        var result = await admin.ListOffsetsAsync(partitions.Select(p => new TopicPartitionOffsetSpec { TopicPartition = p, OffsetSpec = spec }));
        return result.ResultInfos.ToDictionary(r => r.TopicPartitionOffsetError.TopicPartition, r => r.TopicPartitionOffsetError.Offset.Value);
    }

    /// <summary>
    /// The committed offsets, asked by a consumer that never joins the group. Do not use admin.ListConsumerGroupOffsetsAsync for this:
    /// in Confluent.Kafka 2.16.0 it can end the whole process, without an exception, while a new broker creates its first group.
    /// </summary>
    private async Task<Dictionary<TopicPartition, Offset>> CommittedAsync(string group, List<TopicPartition> partitions)
    {
        using var reader = new ConsumerBuilder<Ignore, Ignore>(new ConsumerConfig { BootstrapServers = bootstrapServers, GroupId = group })
            .SetLogHandler((_, _) => { }).Build();
        var giveUp = DateTime.UtcNow.AddSeconds(30);
        while (true)
        {
            try { return (await Task.Run(() => reader.Committed(partitions, TimeSpan.FromSeconds(3)))).ToDictionary(p => p.TopicPartition, p => p.Offset); }
            // A new broker needs a moment before it can answer for its first group.
            catch (KafkaException e) when (DateTime.UtcNow < giveUp && e.Error.Code is
                ErrorCode.NotCoordinatorForGroup or ErrorCode.GroupLoadInProgress or ErrorCode.GroupCoordinatorNotAvailable or ErrorCode.Local_TimedOut)
            {
                await Task.Delay(100);
            }
        }
    }
}
