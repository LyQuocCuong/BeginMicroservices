using System.Collections.Concurrent;
using System.Text.Json;
using Confluent.Kafka;
using Npgsql;

namespace ShopFlow.Inventory;

public sealed class OrderConsumer(Stock stock, IConfiguration config, ILogger<OrderConsumer> log) : BackgroundService
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);
    private readonly ConcurrentDictionary<int, long> next = new();
    private IConsumer<Ignore, string>? consumer;

    /// <summary>Why nothing moves. Null on a good day.</summary>
    public string? Problem { get; private set; }

    protected override Task ExecuteAsync(CancellationToken stopping) => Task.Run(async () =>
    {
        // Every trouble ends the same way: forget everything, and ask the database again where we are.
        for (; !stopping.IsCancellationRequested; await Task.Delay(1000, stopping))
            try { await stock.CreateTablesAsync(stopping); await ReadAsync(stopping); }
            catch (ConsumeException gone) when (gone.Error.Code is ErrorCode.Local_AutoOffsetReset or ErrorCode.OffsetOutOfRange)
            {
                Problem = "Kafka has already deleted events that are missing here. Skip them, and repair the hole from the books of Ordering.";
                log.LogCritical("{Problem} ({Reason})", Problem, gone.Error.Reason);
            }
            catch (Exception trouble) when (trouble is NpgsqlException or KafkaException or PositionMovedException) { Problem = trouble.Message; log.LogWarning("Starting again: {Problem}", trouble.Message); }
    }, stopping);

    private async Task ReadAsync(CancellationToken stopping)
    {
        next.Clear();
        using var reader = new ConsumerBuilder<Ignore, string>(new ConsumerConfig
        {
            BootstrapServers = config["Kafka"],
            GroupId = "inventory",                                    // shares the partitions between the pods, and nothing else
            EnableAutoCommit = true,                                  // TODO Lab 33 (3): Kafka remembers that we have read everything. The restored database has not.
            AutoOffsetReset = AutoOffsetReset.Earliest,               // TODO Lab 33 (3): Kafka has deleted what we need. Should anybody hear about it?
        })
        .SetPartitionsAssignedHandler((reader, partitions) => { foreach (var place in reader.Committed(partitions, Patience)) next[place.Partition] = Math.Max(0, place.Offset.Value); })
        .SetPartitionsRevokedHandler((_, partitions) => partitions.ForEach(p => next.TryRemove(p.Partition, out long _)))
        .Build();
        consumer = reader;
        reader.Subscribe("orders");
        try
        {
            while (!stopping.IsCancellationRequested)
            {
                var first = reader.Consume(TimeSpan.FromSeconds(1));
                if (!next.IsEmpty) Problem = null;
                if (first is null) continue;
                var events = new List<ConsumeResult<Ignore, string>> { first };
                while (events.Count < 500 && reader.Consume(TimeSpan.Zero) is { } more) events.Add(more);
                foreach (var partition in events.GroupBy(e => e.Partition.Value))
                {
                    if (!next.TryGetValue(partition.Key, out var from)) continue;             // taken away from us in the meantime
                    var batch = new Batch(partition.Key, from, partition.Last().Offset + 1, [.. partition.Select(e => JsonSerializer.Deserialize<OrderPlaced>(e.Message.Value, JsonSerializerOptions.Web)!)]);
                    await stock.ReserveAsync(batch);
                    next[partition.Key] = batch.Next;
                }
            }
        }
        finally { consumer = null; reader.Close(); }
    }

    public long? Waiting() => consumer is { } reader && !next.IsEmpty ? next.Sum(p => reader.QueryWatermarkOffsets(new("orders", p.Key), Patience).High - p.Value) : null;

    /// <summary>The first event of every partition that Kafka still has.</summary>
    public Dictionary<int, long> FirstAvailable()
    {
        using var reader = new ConsumerBuilder<Ignore, Ignore>(new ConsumerConfig { BootstrapServers = config["Kafka"], GroupId = "inventory-look" }).Build();
        using var admin = new DependentAdminClientBuilder(reader.Handle).Build();
        return admin.GetMetadata("orders", Patience).Topics.Single().Partitions.ToDictionary(p => p.PartitionId, p => reader.QueryWatermarkOffsets(new("orders", p.PartitionId), Patience).Low.Value);
    }
}
