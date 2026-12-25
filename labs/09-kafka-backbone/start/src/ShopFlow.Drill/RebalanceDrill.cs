using System.Diagnostics;
using Confluent.Kafka;
using ShopFlow.Streaming;

namespace ShopFlow.Drill;

/// <summary>1,200 events per second, three consumers. A fourth one joins after 10 s. How long does a partition stand still?</summary>
public sealed class RebalanceDrill(Cluster cluster)
{
    private const int Partitions = 6;

    private sealed class Progress { public long Next; public TimeSpan At; public TimeSpan LongestGap; public int Owner; }

    public Task RunAsync(string protocol) => cluster.UsingTopicAsync("drill-rebalance", Partitions, async (topic, _) =>
    {
        using var stop = new CancellationTokenSource();
        var clock = Stopwatch.StartNew();
        var progress = Enumerable.Range(0, Partitions).Select(_ => new Progress()).ToArray();
        var producing = Task.Run(async () =>
        {
            using var publisher = new OrderPublisher(OrderPublisher.Settings(cluster.Servers), topic);
            var orders = SampleOrders.Create(100_000, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddMinutes(1)).GetEnumerator();
            for (var sent = 0; !stop.IsCancellationRequested; sent++)
            {
                var due = TimeSpan.FromSeconds(sent / 1200.0) - clock.Elapsed;
                if (due > TimeSpan.Zero) await Task.Delay(due);
                orders.MoveNext();
                publisher.Publish(orders.Current);
            }
        });

        var consumers = Enumerable.Range(1, 3).Select(n => Join(n)).ToList();
        await Task.Delay(TimeSpan.FromSeconds(10));
        var before = Owners();
        Reset();                                        // the first pauses of a new group are not interesting
        consumers.Add(Join(4));
        await Task.Delay(TimeSpan.FromSeconds(12));
        var joining = Reset();
        var after = Owners();
        await stop.CancelAsync();
        await Task.WhenAll([producing, .. consumers]);

        Console.WriteLine($"{protocol}: longest pause per partition while the 4th consumer joined");
        Console.WriteLine($"   read by consumer {before} -> {after}");
        Console.WriteLine($"   {string.Join("   ", joining.Select(g => $"{g.TotalMilliseconds,5:F0} ms"))}      partitions that stood still for more than 300 ms: {joining.Count(g => g.TotalMilliseconds > 300)} of {Partitions}");

        string Owners() => string.Join(' ', progress.Select(p => p.Owner));

        // The longest pause of every partition since the last call.
        TimeSpan[] Reset() => [.. progress.Select(p =>
        {
            lock (p)
            {
                var open = clock.Elapsed - p.At;                // a pause that is still going on counts too
                var longest = open > p.LongestGap ? open : p.LongestGap;
                p.LongestGap = TimeSpan.Zero;
                return longest;
            }
        })];

        Task Join(int number) => Task.Factory.StartNew(() =>
        {
            var config = new ConsumerConfig { GroupId = topic, ClientId = $"consumer-{number}", AutoCommitIntervalMs = 500 };
            if (protocol == "consumer") config.GroupProtocol = GroupProtocol.Consumer;
            else config.PartitionAssignmentStrategy = protocol == "cooperative" ? PartitionAssignmentStrategy.CooperativeSticky : PartitionAssignmentStrategy.Range;
            using var consumer = cluster.Consumer(config, b => b.SetPartitionsRevokedHandler((c, _) => { try { c.Commit(); } catch (KafkaException) { } }));
            consumer.Subscribe(topic);
            while (!stop.IsCancellationRequested)
            {
                if (consumer.Consume(50) is not { } next) continue;
                var p = progress[next.Partition.Value];
                lock (p)
                {
                    if (next.Offset.Value < p.Next) continue;       // read before by the previous owner
                    if (clock.Elapsed - p.At > p.LongestGap) p.LongestGap = clock.Elapsed - p.At;
                    (p.Next, p.At, p.Owner) = (next.Offset.Value + 1, clock.Elapsed, number);
                }
            }
            consumer.Close();
        }, TaskCreationOptions.LongRunning);
    });
}
