using System.Diagnostics;
using Confluent.Kafka;
using ShopFlow.Streaming;

namespace ShopFlow.Drill;

/// <summary>The same 30,000 events with two different keys, read by six consumers that need 1 ms per event.</summary>
public sealed class HotKeyDrill(Cluster cluster)
{
    private const int Partitions = 6;

    public async Task RunAsync()
    {
        var events = SampleOrders.Create(10_000, DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow).ToArray();
        await RunAsync("order id", events, OrderPublisher.KeyOf);
        await RunAsync("country", events, e => e.Country);
    }

    private Task RunAsync(string name, OrderEvent[] events, Func<OrderEvent, string> key) => cluster.UsingTopicAsync("drill-key", Partitions, (topic, _) =>
    {
        Console.WriteLine($"--- key = {name}");
        cluster.Publish(topic, events, key);

        // One consumer per partition: what a group of six would get.
        var clock = Stopwatch.StartNew();
        var drained = new (int Events, TimeSpan At)[Partitions];
        var threads = Enumerable.Range(0, Partitions).Select(p => new Thread(() => drained[p] = Drain(topic, p, clock))).ToArray();
        foreach (var thread in threads) thread.Start();
        foreach (var thread in threads) thread.Join();

        for (var p = 0; p < Partitions; p++)
            Console.WriteLine($"partition {p}   {drained[p].Events,6:N0} events ({100.0 * drained[p].Events / events.Length,4:F1}%)   done after {drained[p].At.TotalSeconds,5:F1} s");
        Console.WriteLine($"lag 0 after {drained.Max(d => d.At.TotalSeconds):F1} s");
        return Task.CompletedTask;
    });

    private (int, TimeSpan) Drain(string topic, int partition, Stopwatch clock)
    {
        using var consumer = cluster.Consumer(new ConsumerConfig { GroupId = "drill-key", EnableAutoCommit = false });
        var end = consumer.QueryWatermarkOffsets(new TopicPartition(topic, partition), TimeSpan.FromSeconds(10)).High.Value;
        consumer.Assign(new TopicPartitionOffset(topic, partition, Offset.Beginning));
        var busyUntil = clock.Elapsed;
        for (var done = 0; done < end; done++)
        {
            consumer.Consume();
            busyUntil += TimeSpan.FromMilliseconds(1);
            if (busyUntil - clock.Elapsed is var ahead && ahead > TimeSpan.FromMilliseconds(20)) Thread.Sleep(ahead);
        }
        return ((int)end, clock.Elapsed);
    }
}
