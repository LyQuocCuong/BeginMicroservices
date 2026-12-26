using System.Diagnostics;
using Confluent.Kafka;
using Confluent.Kafka.Admin;
using ShopFlow.Streaming;

namespace ShopFlow.Drill;

public sealed class Cluster(string servers)
{
    public string Servers => servers;

    // Clients shout about every broken connection. In these drills broken connections are the plan.
    public IAdminClient Admin() => new AdminClientBuilder(new AdminClientConfig { BootstrapServers = servers })
        .SetLogHandler((_, _) => { }).SetErrorHandler((_, _) => { }).Build();

    public IConsumer<string, byte[]> Consumer(ConsumerConfig config, Action<ConsumerBuilder<string, byte[]>>? with = null)
    {
        config.BootstrapServers = servers;
        config.AutoOffsetReset ??= AutoOffsetReset.Earliest;
        var builder = new ConsumerBuilder<string, byte[]>(config).SetLogHandler((_, _) => { }).SetErrorHandler((_, _) => { });
        with?.Invoke(builder);
        return builder.Build();
    }

    /// <summary>A topic that exists only during one drill.</summary>
    public async Task UsingTopicAsync(string name, int partitions, Func<string, IAdminClient, Task> work)
    {
        using var admin = Admin();
        var topic = $"{name}-{DateTime.UtcNow:HHmmss}";
        await OrdersTopic.CreateAsync(admin, topic, partitions);
        try { await work(topic, admin); }
        finally { await admin.DeleteTopicsAsync([topic]); }
    }

    public void Publish(string topic, IEnumerable<OrderEvent> events, Func<OrderEvent, string>? key = null)
    {
        var clock = Stopwatch.StartNew();
        var (stored, failed) = (0, 0);
        using var publisher = new OrderPublisher(OrderPublisher.Settings(servers), topic, key);
        foreach (var e in events)
            publisher.Publish(e, r => { if (r.Error.IsError) Interlocked.Increment(ref failed); else Interlocked.Increment(ref stored); });
        publisher.Flush();
        Console.WriteLine($"{stored:N0} events stored in {topic}, {failed} failed, {clock.Elapsed.TotalSeconds:F1} s");
    }

    /// <summary>Every record of the topic, from the oldest to the end as it is now.</summary>
    public IEnumerable<ConsumeResult<string, byte[]>> ReadAll(string topic, int partitions)
    {
        using var consumer = Consumer(new ConsumerConfig { GroupId = "drill-reader", EnableAutoCommit = false });
        var all = Enumerable.Range(0, partitions).Select(p => new TopicPartition(topic, p)).ToArray();
        var left = all.Sum(p => { var w = consumer.QueryWatermarkOffsets(p, TimeSpan.FromSeconds(10)); return w.High.Value - w.Low.Value; });
        consumer.Assign(all.Select(p => new TopicPartitionOffset(p, Offset.Beginning)));
        for (; left > 0; left--) yield return consumer.Consume();
    }

    /// <summary>Right after a topic was created, a broker that has not heard of it yet answers "unknown topic": ask again, for up to 5 seconds.</summary>
    private static async Task<List<TopicPartitionInfo>> PartitionsAsync(IAdminClient admin, string topic)
    {
        for (var attempt = 1; ; attempt++)
        {
            try { return (await admin.DescribeTopicsAsync(TopicCollection.OfTopicNames([topic]))).TopicDescriptions[0].Partitions; }
            catch (KafkaException) when (attempt < 25) { await Task.Delay(200); }
        }
    }

    public async Task PrintTopicAsync(IAdminClient admin, string topic)
    {
        foreach (var p in await PartitionsAsync(admin, topic))
            Console.WriteLine($"partition {p.Partition}   leader {p.Leader?.Id.ToString() ?? "none"}   replicas {Ids(p.Replicas)}   in sync {Ids(p.ISR)}");
        static string Ids(IEnumerable<Node> nodes) => string.Join(',', nodes.Select(n => n.Id).Order());
    }

    /// <summary>Waits until every partition has all its replicas in sync again.</summary>
    public async Task UntilInSyncAsync(IAdminClient admin, string topic)
    {
        while (true)
        {
            var partitions = await PartitionsAsync(admin, topic);
            if (partitions.All(p => p.ISR.Count == p.Replicas.Count)) return;
            await Task.Delay(200);
        }
    }
}
