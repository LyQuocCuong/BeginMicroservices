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
        // TODO Lab 09 (3): for every partition, compare the end of the log with the offset this group has committed.
        //   - OffsetsAsync(partitions, OffsetSpec.Latest()) gives the end, OffsetSpec.Earliest() the oldest event that still exists
        //   - CommittedAsync(group, partitions) gives the committed offsets of the group, without joining it
        //   - a new group has committed nothing (Offset.Unset): it will start at the oldest event, so count from there
        await Task.CompletedTask;
        throw new NotImplementedException("TODO Lab 09 (3)");
    }

    /// <summary>
    /// Moves a group back to the first event at or after <paramref name="from"/>, or to the oldest one when null.
    /// Kafka refuses while the group has running consumers.
    /// </summary>
    public async Task ResetAsync(string group, string topic, DateTimeOffset? from)
    {
        // TODO Lab 09 (6): find the target offset of every partition, then write it for the group.
        //   - OffsetSpec.Earliest(), or OffsetSpec.ForTimestamp(...) in Unix milliseconds
        //   - a partition without any event that recent answers -1. Do not commit that: where should the group go instead?
        //   - admin.AlterConsumerGroupOffsetsAsync refuses while the group has running consumers (ErrorCode.UnknownMemberId in the
        //     results of the AlterConsumerGroupOffsetsException). Turn it into an InvalidOperationException that says
        //     "still has running consumers"
        await Task.CompletedTask;
        throw new NotImplementedException("TODO Lab 09 (6)");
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
