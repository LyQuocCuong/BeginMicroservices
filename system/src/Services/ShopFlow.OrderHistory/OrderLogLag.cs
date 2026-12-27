using Confluent.Kafka;

namespace ShopFlow.OrderHistory;

/// <summary>
/// How many events a generation has not saved yet: the number to put an alert on, see LagMeter. Asked with a consumer that never joins the group,
/// because the admin call for it can end the whole process in Confluent.Kafka 2.16.0 (Lab 12).
/// </summary>
public sealed class OrderLogLag(string kafka, string topic)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(3);

    /// <returns>null: Kafka does not answer, or the topic does not exist yet.</returns>
    public Task<long?> OfAsync(string generation) => Task.Run(() =>
    {
        try
        {
            using var reader = new ConsumerBuilder<Ignore, Ignore>(new ConsumerConfig { BootstrapServers = kafka, GroupId = ReadModelSettings.GroupOf(generation) })
                .SetLogHandler((_, _) => { }).SetErrorHandler((_, _) => { }).Build();
            using var admin = new DependentAdminClientBuilder(reader.Handle).Build();
            var partitions = admin.GetMetadata(topic, Timeout).Topics[0].Partitions.Select(p => new TopicPartition(topic, p.PartitionId)).ToList();
            if (partitions.Count == 0) return (long?)null;

            return reader.Committed(partitions, Timeout).Sum(done =>
            {
                var log = reader.QueryWatermarkOffsets(done.TopicPartition, Timeout);
                return log.High.Value - (done.Offset == Offset.Unset ? log.Low.Value : done.Offset.Value);
            });
        }
        catch (KafkaException) { return null; }
    });
}
