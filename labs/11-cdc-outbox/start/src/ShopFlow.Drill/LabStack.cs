using System.Diagnostics;
using Confluent.Kafka;
using Npgsql;
using ShopFlow.Analytics;
using ShopFlow.Cdc;
using ShopFlow.Ordering;
using ShopFlow.WarehouseAdapter;

namespace ShopFlow.Drill;

/// <summary>The three containers of docker-compose.yml, and what every drill needs from them.</summary>
public sealed class LabStack : IAsyncDisposable
{
    public const string Slot = "ordering_outbox";
    public string Kafka => "localhost:21101";
    public NpgsqlDataSource Ordering { get; } = Database("ordering");
    public NpgsqlDataSource Warehouse { get; } = Database("warehouse");
    public NpgsqlDataSource Analytics { get; } = Database("analytics");
    public ConnectClient Connect { get; } = new(new Uri("http://localhost:21102/"));

    private static NpgsqlDataSource Database(string name) => NpgsqlDataSource.Create(
        $"Host=localhost;Port=21100;Database={name};Username=postgres;Password=shopflow;Maximum Pool Size=40;Command Timeout=120");

    public async Task SetupAsync()
    {
        await OrderingDatabase.CreateAsync(Ordering);
        foreach (var name in new[] { "warehouse", "analytics" })
            if (await NumberAsync(Ordering, $"SELECT count(*) FROM pg_database WHERE datname = '{name}'") == 0) await RunAsync(Ordering, $"CREATE DATABASE {name}");
        await RunAsync(Ordering, "CREATE EXTENSION IF NOT EXISTS pg_stat_statements");
        await new LegacyWarehouse(Warehouse).CreateAsync();
        await new SalesStore(Analytics).CreateAsync();
        await Topics.CreateAsync(Kafka, Topics.Orders, Topics.Shipments);
    }

    /// <summary>Every measurement starts the same way: no connectors, no slots, empty tables.</summary>
    public async Task ResetAsync()
    {
        await SetupAsync();
        foreach (var name in new[] { "outbox", "raw-orders" })
        {
            if (await Connect.StatusAsync(name) is null) continue;
            await Connect.StopAsync(name);
            await Connect.ForgetPositionAsync(name);
            await Connect.DeleteAsync(name);
        }
        await RunAsync(Ordering, "SELECT pg_drop_replication_slot(slot_name) FROM pg_replication_slots WHERE slot_name IN ('ordering_outbox', 'raw_orders') AND NOT active");
        await RunAsync(Ordering, "TRUNCATE ordering.outbox, ordering.orders");
        await RunAsync(Analytics, "TRUNCATE inbox, sales");
        await RunAsync(Ordering, "CHECKPOINT");
    }

    public async Task StartOutboxConnectorAsync(Action<Dictionary<string, string>>? change = null)
    {
        var config = ConnectClient.Load("outbox");
        change?.Invoke(config);
        await Connect.PutAsync("outbox", config);
        await Connect.UntilRunningAsync("outbox");
        await UntilAsync(async () => await new SlotMonitor(Ordering).ReadAsync(Slot) is { Active: true }, "the connector reads the slot");
    }

    public async Task LegacyAsync(int delivery, string order, char status)
    {
        var legacy = new LegacyWarehouse(Warehouse);
        if (await NumberAsync(Warehouse, $"SELECT count(*) FROM shp_dlv WHERE dlv_no = {delivery}") == 0) await legacy.AddAsync(delivery, order, "G");
        await legacy.SetStatusAsync(delivery, status);
        Console.WriteLine($"shp_dlv: delivery {delivery} has stat_cd {status}");
    }

    public async Task PrintStatusAsync()
    {
        foreach (var name in new[] { "outbox", "warehouse", "raw-orders" })
            if (await Connect.StatusAsync(name) is { } s) Console.WriteLine($"connector {name,-11} {s.Connector}, task {s.Task}{(s.Error is null ? "" : $"\n          {s.Error}")}");
        foreach (var name in new[] { Slot, "legacy_warehouse", "raw_orders" })
        {
            if (await new SlotMonitor(Ordering).ReadAsync(name) is not { } slot) continue;
            var (health, reason) = SlotMonitor.Judge(slot, SlotLimits.Default);
            Console.WriteLine($"slot {name,-16} {health}: {reason}   wal_status={slot.WalStatus} retained={slot.RetainedBytes / 1048576.0:F1} MB safe={(slot.SafeBytes is { } safe ? $"{safe >> 20} MB" : "no limit")}");
        }
        Console.WriteLine($"pg_wal on disk   {await WalFilesAsync() / 1048576.0:F0} MB");
    }

    public Task<long> WalFilesAsync() => NumberAsync(Ordering, "SELECT sum(size)::bigint FROM pg_ls_waldir()");
    public Task<long> WalPositionAsync() => NumberAsync(Ordering, "SELECT pg_wal_lsn_diff(pg_current_wal_lsn(), '0/0')::bigint");

    /// <summary>Orders from 8 customers at a time, as fast as it goes.</summary>
    public async Task<OrderEvent[]> PlaceAsync(int count, OrderStore? store = null, string? prefix = null)
    {
        store ??= new OrderStore(Ordering);
        prefix ??= $"SO-{DateTime.UtcNow:HHmmss}";
        var events = new OrderEvent[count];
        await Parallel.ForAsync(0, count, new ParallelOptions { MaxDegreeOfParallelism = 8 },
            async (i, ct) => events[i] = await store.PlaceAsync($"{prefix}-{i:D6}", $"customer-{i % 1000}", i % 10 < 7 ? "VN" : "SG", 100_000 + i % 50 * 10_000, ct));
        return events;
    }

    /// <summary>A consumer that starts at the current end of the topic.</summary>
    public IConsumer<string, string> ConsumeFromNow(string topic)
    {
        var consumer = new ConsumerBuilder<string, string>(new ConsumerConfig { BootstrapServers = Kafka, GroupId = "drill", EnableAutoCommit = false, FetchWaitMaxMs = 10 })
            .SetLogHandler((_, _) => { }).Build();
        var partitions = consumer.PartitionsOf(topic);
        consumer.Assign(partitions.Select(p => new TopicPartitionOffset(p, consumer.QueryWatermarkOffsets(p, TimeSpan.FromSeconds(10)).High)));
        return consumer;
    }

    public static async Task<long> NumberAsync(NpgsqlDataSource db, string sql)
    {
        await using var command = db.CreateCommand(sql);
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    public static async Task RunAsync(NpgsqlDataSource db, string sql)
    {
        await using var command = db.CreateCommand(sql);
        await command.ExecuteNonQueryAsync();
    }

    public static async Task UntilAsync(Func<Task<bool>> condition, string what, int seconds = 60)
    {
        var clock = Stopwatch.StartNew();
        while (!await condition())
        {
            if (clock.Elapsed.TotalSeconds > seconds) throw new TimeoutException($"waited {seconds} s until {what}");
            await Task.Delay(50);
        }
    }

    public async ValueTask DisposeAsync()
    {
        Connect.Dispose();
        await Ordering.DisposeAsync();
        await Warehouse.DisposeAsync();
        await Analytics.DisposeAsync();
    }
}

public static class PartitionsExtensions
{
    public static IEnumerable<TopicPartition> PartitionsOf(this IClient client, string topic)
    {
        using var admin = new DependentAdminClientBuilder(client.Handle).Build();
        return [.. admin.GetMetadata(topic, TimeSpan.FromSeconds(10)).Topics[0].Partitions.Select(p => new TopicPartition(topic, p.PartitionId))];
    }
}
