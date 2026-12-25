using System.Collections.Concurrent;
using System.Diagnostics;
using Confluent.Kafka;
using ShopFlow.Streaming;

namespace ShopFlow.Drill;

/// <summary>
/// 500 events per second for 40 s. One of the three brokers goes away after 8 s and comes back after 25 s.
/// Afterwards the topic is read completely and compared with what the producer was told.
/// </summary>
public sealed class BrokerDrill(Cluster cluster)
{
    private const int PerSecond = 500;

    public Task RunAsync(string how, Acks acks, string broker) => cluster.UsingTopicAsync("drill-broker", 6, async (topic, admin) =>
    {
        if (how is not ("kill" or "stop")) throw new ArgumentException("--how kill or stop");
        Console.WriteLine($"docker {how} {broker}, acks={acks}");
        var settings = OrderPublisher.Settings(cluster.Servers);
        if (acks != Acks.All) (settings.Acks, settings.EnableIdempotence) = (acks, false);
        settings.LogConnectionClose = false;

        var events = SampleOrders.Create(PerSecond * 40 / 3, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddSeconds(40)).ToArray();
        var confirmed = new ConcurrentDictionary<Guid, double>();
        var errors = new ConcurrentBag<string>();
        var clock = Stopwatch.StartNew();
        var backInSync = Task.FromResult(TimeSpan.Zero);
        var gone = false;
        try
        {
            using var publisher = new OrderPublisher(settings, topic);
            var broken = Task.Run(async () =>
            {
                await Task.Delay(TimeSpan.FromSeconds(8));
                gone = true;
                await DockerAsync(how, broker);
                Console.WriteLine($"{clock.Elapsed.TotalSeconds,5:F1} s  {broker} is gone");
                await Task.Delay(TimeSpan.FromSeconds(12));
                await cluster.PrintTopicAsync(admin, topic);
                await Task.Delay(TimeSpan.FromSeconds(25) - clock.Elapsed is var rest && rest > TimeSpan.Zero ? rest : TimeSpan.Zero);
                await DockerAsync("start", broker);
                gone = false;
                var started = clock.Elapsed;
                Console.WriteLine($"{started.TotalSeconds,5:F1} s  {broker} is started again");
                await cluster.UntilInSyncAsync(admin, topic);
                backInSync = Task.FromResult(clock.Elapsed - started);
            });

            for (var i = 0; i < events.Length; i++)
            {
                var due = TimeSpan.FromSeconds((double)i / PerSecond) - clock.Elapsed;
                if (due > TimeSpan.Zero) await Task.Delay(due);
                var (e, sent) = (events[i], clock.Elapsed);
                publisher.Publish(e, r =>
                {
                    if (r.Error.IsError) errors.Add(r.Error.Reason);
                    else confirmed[e.EventId] = (clock.Elapsed - sent).TotalMilliseconds;
                });
            }
            publisher.Flush();
            await broken;
        }
        finally { if (gone) await DockerAsync("start", broker); }

        var stored = cluster.ReadAll(topic, 6).CountBy(r => OrderEvent.FromBytes(r.Message.Value).EventId).ToDictionary(p => p.Key, p => p.Value);
        var waits = confirmed.Values.Order().ToArray();
        Console.WriteLine($"""
            sent {events.Length:N0}   confirmed {confirmed.Count:N0}   errors {errors.Count:N0} {string.Join(" / ", errors.Distinct())}
            confirmed but not in the topic (LOST)   {confirmed.Keys.Count(id => !stored.ContainsKey(id)):N0}
            stored more than once                   {stored.Values.Count(n => n > 1):N0}
            wait for the confirmation               p50 {waits[waits.Length / 2]:F1} ms   longest {waits[^1] / 1000:F2} s   over 1 s: {waits.Count(w => w > 1000):N0} events
            all replicas in sync again              {(await backInSync).TotalSeconds:F1} s after the restart
            """);
    });

    private static async Task DockerAsync(string command, string container)
    {
        using var docker = Process.Start(new ProcessStartInfo("docker", [command, container]) { RedirectStandardOutput = true })!;
        await docker.WaitForExitAsync();
        if (docker.ExitCode != 0) throw new InvalidOperationException($"docker {command} {container} failed");
    }
}
