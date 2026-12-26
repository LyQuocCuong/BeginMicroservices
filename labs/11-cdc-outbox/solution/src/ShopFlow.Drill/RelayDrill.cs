using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using ShopFlow.Cdc;
using ShopFlow.Ordering;

namespace ShopFlow.Drill;

/// <summary>Same orders, three relays. How late are the events, and what does the database pay?</summary>
public sealed class RelayDrill(LabStack lab)
{
    public async Task RunAsync(string relay, int intervalMs, int rate, int seconds, int history, bool index)
    {
        await lab.ResetAsync();
        await SeedAsync(history, index);

        using var stop = new CancellationTokenSource();
        var polling = Task.CompletedTask;
        using var poller = new PollingRelay(lab.Ordering, lab.Kafka);
        if (relay == "poll") polling = poller.RunAsync(TimeSpan.FromMilliseconds(intervalMs), stop.Token);
        if (relay == "cdc") await lab.StartOutboxConnectorAsync(config => config["poll.interval.ms"] = intervalMs.ToString(CultureInfo.InvariantCulture));

        var committing = new ConcurrentDictionary<Guid, long>();
        var store = new OrderStore(lab.Ordering) { BeforeCommit = e => committing[e.EventId] = Stopwatch.GetTimestamp() };
        await SellAsync(store, 50, 1);                                      // warm up: connections, JIT, topic metadata
        await Task.Delay(TimeSpan.FromMilliseconds(Math.Max(3000, intervalMs * 2)));
        committing.Clear();

        using var consumer = lab.ConsumeFromNow(Topics.Orders);
        var latency = new List<double>();
        using var selling = new CancellationTokenSource();
        var expected = relay == "none" ? 0 : rate * seconds;
        var reading = Task.Run(() =>
        {
            while (latency.Count < expected && !selling.IsCancellationRequested)
                if (consumer.Consume(TimeSpan.FromMilliseconds(50)) is { } r && committing.TryGetValue(OrderEvent.FromJson(r.Message.Value).EventId, out var sent))
                    latency.Add(Stopwatch.GetElapsedTime(sent).TotalMilliseconds);
        });

        await LabStack.RunAsync(lab.Ordering, "SELECT pg_stat_statements_reset()");
        var (cpu, connectCpu, wal, clock) = (await CpuAsync("sf11-postgres"), await CpuAsync("sf11-connect"), await lab.WalPositionAsync(), Stopwatch.StartNew());
        if (rate > 0) await SellAsync(store, rate, seconds);
        if (clock.Elapsed.TotalSeconds < seconds) await Task.Delay(TimeSpan.FromSeconds(seconds) - clock.Elapsed);
        var time = clock.Elapsed.TotalSeconds;
        cpu = await CpuAsync("sf11-postgres") - cpu;
        connectCpu = await CpuAsync("sf11-connect") - connectCpu;
        wal = await lab.WalPositionAsync() - wal;

        // Everything that is not an order: the queries of the relay, or the heartbeat of Debezium.
        const string relayQueries = "FROM pg_stat_statements WHERE query LIKE '%published_at%' OR query LIKE '%heartbeat%' OR query LIKE '%logical_emit_message%'";
        var calls = await LabStack.NumberAsync(lab.Ordering, $"SELECT coalesce(sum(calls), 0) {relayQueries}");
        var busy = await LabStack.NumberAsync(lab.Ordering, $"SELECT coalesce(sum(total_exec_time), 0) {relayQueries}");

        await Task.WhenAny(reading, Task.Delay(TimeSpan.FromSeconds(30)));
        await selling.CancelAsync();
        await reading;
        await stop.CancelAsync();
        await polling;

        latency.Sort();
        string At(double part) => latency.Count == 0 ? "-" : $"{latency[(int)((latency.Count - 1) * part)]:F0} ms";
        var name = relay == "none" ? relay : $"{relay} {intervalMs} ms{(index ? "" : ", no index")}";
        Console.WriteLine($"{name,-22} {rate}/s  events {latency.Count}/{expected}  p50 {At(.5)}  p95 {At(.95)}  max {At(1)}  | relay queries {calls} = {busy} ms" +
                          $" | postgres CPU {cpu / time / 10_000:F1}%  connect CPU {connectCpu / time / 10_000:F1}%  WAL {wal / 1048576.0:F1} MB");
    }

    private async Task SeedAsync(int rows, bool index)
    {
        // Yesterday's events, sent long ago and kept for a while. This is what a relay without an index reads again and again.
        await new OutboxPartitions(lab.Ordering).CreateAsync(DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1), 1);
        await LabStack.RunAsync(lab.Ordering, $$"""
            INSERT INTO ordering.outbox (id, aggregatetype, aggregateid, type, payload, occurred_at, published_at)
            SELECT gen_random_uuid(), 'orders', 'OLD-' || n, 'OrderPlaced',
                   jsonb_build_object('eventId', gen_random_uuid(), 'orderId', 'OLD-' || n, 'sequence', 1, 'type', 'OrderPlaced', 'country', 'VN', 'amount', 150000, 'occurredAt', now()),
                   (now() AT TIME ZONE 'utc')::date - interval '1 hour', now()
            FROM generate_series(1, {{rows}}) n
            """);
        await LabStack.RunAsync(lab.Ordering, "DROP INDEX IF EXISTS ordering.outbox_unpublished");
        if (index) await LabStack.RunAsync(lab.Ordering, "CREATE INDEX outbox_unpublished ON ordering.outbox (seq) WHERE published_at IS NULL");
        await LabStack.RunAsync(lab.Ordering, "VACUUM ANALYZE ordering.outbox");
        await LabStack.RunAsync(lab.Ordering, "CHECKPOINT");
    }

    private static async Task SellAsync(OrderStore store, int rate, int seconds)
    {
        var (clock, orders, run) = (Stopwatch.StartNew(), new List<Task>(), Guid.NewGuid().ToString("N")[..8]);
        for (var i = 0; i < rate * seconds; i++)
        {
            var due = TimeSpan.FromSeconds((double)i / rate) - clock.Elapsed;
            if (due > TimeSpan.Zero) await Task.Delay(due);
            orders.Add(store.PlaceAsync($"SO-{run}-{i}", "customer", "VN", 150_000));
        }
        await Task.WhenAll(orders);
    }

    /// <summary>CPU microseconds that a container has used so far.</summary>
    private static async Task<long> CpuAsync(string container)
    {
        using var docker = Process.Start(new ProcessStartInfo("docker", $"exec {container} cat /sys/fs/cgroup/cpu.stat") { RedirectStandardOutput = true })!;
        var line = (await docker.StandardOutput.ReadToEndAsync()).Split('\n').First(l => l.StartsWith("usage_usec", StringComparison.Ordinal));
        await docker.WaitForExitAsync();
        return long.Parse(line.Split(' ')[1], CultureInfo.InvariantCulture);
    }
}
