using System.Diagnostics;
using Confluent.Kafka;
using ShopFlow.Analytics;
using ShopFlow.Cdc;
using ShopFlow.Ordering;

namespace ShopFlow.Drill;

/// <summary>Break 1: nobody reads the replication slot.</summary>
public sealed class SlotDrill(LabStack lab)
{
    private readonly SlotMonitor _monitor = new(lab.Ordering);

    public async Task FillAsync(int orders)
    {
        await lab.ResetAsync();
        await lab.StartOutboxConnectorAsync();
        await lab.PlaceAsync(20);
        await Task.Delay(TimeSpan.FromSeconds(8));                          // the first events are read and confirmed
        using var consumer = lab.ConsumeFromNow(Topics.Orders);
        await lab.Connect.StopAsync("outbox");
        await PrintAsync("connector stopped");

        var sent = new HashSet<Guid>();
        for (var round = 1; round <= 3; round++)
        {
            foreach (var e in await lab.PlaceAsync(orders, prefix: $"SO-{DateTime.UtcNow:HHmmss}-{round}")) sent.Add(e.EventId);
            await LabStack.RunAsync(lab.Ordering, "CHECKPOINT");            // would delete old WAL files, if it were allowed to
            await PrintAsync($"{sent.Count:N0} orders later");
        }

        var clock = Stopwatch.StartNew();
        await lab.Connect.ResumeAsync("outbox");
        var received = Read(consumer, sent.Count, e => sent.Contains(e.EventId), TimeSpan.FromMinutes(2));
        Console.WriteLine($"connector resumed: {received.Select(e => e.EventId).Distinct().Count():N0} of {sent.Count:N0} events arrived ({received.Count - received.DistinctBy(e => e.EventId).Count()} twice), all within {clock.Elapsed.TotalSeconds:F1} s");
        await LabStack.UntilAsync(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(2));
            await LabStack.RunAsync(lab.Ordering, "CHECKPOINT");
            return (await _monitor.ReadAsync(LabStack.Slot))!.RetainedBytes < 1 << 20;
        }, "the slot moves on");
        await PrintAsync("caught up");
    }

    /// <summary>The connector is fine and says RUNNING. But the outbox is quiet, and another table of the same server is busy.</summary>
    public async Task QuietAsync(bool heartbeat)
    {
        await lab.ResetAsync();
        await lab.StartOutboxConnectorAsync(config => { if (!heartbeat) config.Remove("heartbeat.action.query"); });
        await lab.PlaceAsync(20);
        await Task.Delay(TimeSpan.FromSeconds(8));
        await PrintAsync($"heartbeat query: {(heartbeat ? "yes" : "no")}");
        await LabStack.RunAsync(lab.Warehouse, "CREATE TABLE IF NOT EXISTS stock_count (sku int, counted int, note text)");
        for (var i = 1; i <= 6; i++)
        {
            await LabStack.RunAsync(lab.Warehouse, "INSERT INTO stock_count SELECT n, n % 50, repeat('x', 400) FROM generate_series(1, 100000) n");
            await LabStack.RunAsync(lab.Ordering, "CHECKPOINT");
            await Task.Delay(TimeSpan.FromSeconds(10));                     // time for two heartbeats
            await PrintAsync($"stock count {i}");
        }
        await LabStack.RunAsync(lab.Warehouse, "DROP TABLE stock_count");
        Console.WriteLine($"connector: {await lab.Connect.StatusAsync("outbox")}");
    }

    public async Task LoseAsync(bool keepRows)
    {
        await lab.ResetAsync();
        await LabStack.RunAsync(lab.Ordering, "ALTER SYSTEM SET max_slot_wal_keep_size = '64MB'");
        await LabStack.RunAsync(lab.Ordering, "SELECT pg_reload_conf()");
        try
        {
            using var consumer = lab.ConsumeFromNow(Topics.Orders);
            var store = new SalesStore(lab.Analytics);
            await lab.StartOutboxConnectorAsync();
            var before = await lab.PlaceAsync(1000);
            await store.SaveAsync(Read(consumer, before.Length, _ => true, TimeSpan.FromSeconds(30)));
            await Task.Delay(TimeSpan.FromSeconds(8));
            await lab.Connect.StopAsync("outbox");

            var during = await lab.PlaceAsync(1000);
            if (!keepRows) await LabStack.RunAsync(lab.Ordering, "DELETE FROM ordering.outbox");     // "delete right after insert"
            await LabStack.RunAsync(lab.Warehouse, "CREATE TABLE IF NOT EXISTS stock_count (sku int, counted int, note text)");
            while ((await _monitor.ReadAsync(LabStack.Slot))!.WalStatus != "lost")
            {
                await LabStack.RunAsync(lab.Warehouse, "INSERT INTO stock_count SELECT n, n % 50, repeat('x', 400) FROM generate_series(1, 50000) n");
                await LabStack.RunAsync(lab.Ordering, "CHECKPOINT");
                await PrintAsync("connector stopped, stock count running");
            }
            await LabStack.RunAsync(lab.Warehouse, "DROP TABLE stock_count");

            await lab.Connect.ResumeAsync("outbox");
            Console.WriteLine($"resume  -> {(await lab.Connect.UntilFailedAsync("outbox")).Error}");
            await lab.Connect.StopAsync("outbox");
            await _monitor.DropLostAsync(LabStack.Slot);
            var clock = Stopwatch.StartNew();
            await lab.Connect.ResumeAsync("outbox");
            await lab.Connect.UntilRunningAsync("outbox");
            var after = await lab.PlaceAsync(1000);
            var received = Read(consumer, int.MaxValue, _ => true, TimeSpan.FromSeconds(15));
            var fresh = 0;
            foreach (var batch in received.Chunk(500)) fresh += await store.SaveAsync(batch);
            var (orders, _) = await store.TotalAsync();
            Console.WriteLine($"slot dropped, connector resumed: {received.Count:N0} events came, {fresh:N0} were new, {received.Count - fresh:N0} had been seen before");
            Console.WriteLine($"orders in Ordering {before.Length + during.Length + after.Length:N0}, orders in Analytics {orders:N0}  ->  LOST {before.Length + during.Length + after.Length - orders:N0}");
        }
        finally
        {
            await LabStack.RunAsync(lab.Ordering, "ALTER SYSTEM RESET max_slot_wal_keep_size");
            await LabStack.RunAsync(lab.Ordering, "SELECT pg_reload_conf()");
        }
    }

    /// <summary>Reads until <paramref name="count"/> different events came, or nothing comes any more.</summary>
    private static List<OrderEvent> Read(IConsumer<string, string> consumer, int count, Func<OrderEvent, bool> mine, TimeSpan patience)
    {
        var (events, seen, quiet) = (new List<OrderEvent>(), new HashSet<Guid>(), Stopwatch.StartNew());
        while (seen.Count < count && quiet.Elapsed < patience)
        {
            if (consumer.Consume(TimeSpan.FromMilliseconds(100)) is not { } r) continue;
            var e = OrderEvent.FromJson(r.Message.Value);
            if (!mine(e)) continue;
            events.Add(e);
            seen.Add(e.EventId);
            quiet.Restart();
        }
        return events;
    }

    private async Task PrintAsync(string moment)
    {
        var slot = (await _monitor.ReadAsync(LabStack.Slot))!;
        Console.WriteLine($"{moment,-42} slot {slot.WalStatus,-10} retained {(slot.RetainedBytes is { } b ? $"{b / 1048576.0:F1} MB" : "-"),9}   pg_wal {await lab.WalFilesAsync() / 1048576.0:F0} MB");
    }
}
