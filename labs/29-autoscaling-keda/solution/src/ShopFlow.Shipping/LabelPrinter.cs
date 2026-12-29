using Confluent.Kafka;
using Microsoft.Extensions.Options;
using Npgsql;

namespace ShopFlow.Shipping;

/// <summary>Takes orders from Kafka, asks the carrier for a label, and saves it. Pods of this service come and go all day.</summary>
public sealed class LabelPrinter(IOptions<ShippingOptions> options, ILogger<LabelPrinter> log) : BackgroundService
{
    private const int BatchSize = 40;
    private readonly ShippingOptions _options = options.Value;
    private readonly List<ConsumeResult<string, string>> _batch = [];
    private NpgsqlDataSource _database = null!;

    // Consume() blocks its thread, so the loop gets one of its own.
    protected override Task ExecuteAsync(CancellationToken ct) =>
        Task.Factory.StartNew(() => Run(ct), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private void Run(CancellationToken ct)
    {
        using var database = _database = NpgsqlDataSource.Create(_options.Database);
        using var consumer = new ConsumerBuilder<string, string>(new ConsumerConfig
            {
                BootstrapServers = _options.Kafka,
                GroupId = _options.Group,
                GroupProtocol = GroupProtocol.Consumer,         // the broker moves only the partitions that have to move (Lab 09)
                AutoOffsetReset = AutoOffsetReset.Earliest,
                EnableAutoCommit = false,                       // done means saved, not read
            })
            // The next owner starts at our last commit, so finish what we have before we give it away.
            .SetPartitionsRevokedHandler((c, _) => FinishBatch(c))
            .SetPartitionsLostHandler((_, _) => _batch.Clear())
            .Build();

        consumer.Subscribe(_options.Topic);
        try
        {
            while (!ct.IsCancellationRequested)
            {
                ConsumeResult<string, string>? order = null;
                try { order = consumer.Consume(TimeSpan.FromMilliseconds(100)); }
                catch (ConsumeException e) when (!e.Error.IsFatal) { log.LogWarning("Consume: {Reason}", e.Error.Reason); }
                if (order is not null) _batch.Add(order);
                if (_batch.Count == BatchSize || order is null) FinishBatch(consumer);
            }
        }
        catch
        {
            _batch.Clear();     // not saved and not committed: another pod reads it again
            throw;
        }
        // Kubernetes says SIGTERM, and we say goodbye to Kafka. Without that the partitions wait 45 seconds for a pod that is gone.
        finally { consumer.Close(); }
    }

    private void FinishBatch(IConsumer<string, string> consumer)
    {
        if (_batch.Count == 0) return;
        // One message per order, so the order inside of a batch does not matter here. If it does: group by key first.
        Parallel.ForEachAsync(_batch, new ParallelOptions { MaxDegreeOfParallelism = _options.Parallelism }, async (order, ct) => await Ship(order.Message.Key, ct)).GetAwaiter().GetResult();
        try { consumer.Commit(_batch.GroupBy(o => o.TopicPartition).Select(p => new TopicPartitionOffset(p.Key, p.Max(o => o.Offset.Value) + 1))); }
        // Saved but not committed: the orders come again, and the database knows them already.
        catch (KafkaException e) { log.LogWarning("Commit: {Reason}", e.Error.Reason); }
        _batch.Clear();
    }

    private async Task Ship(string orderId, CancellationToken ct)
    {
        await Task.Delay(_options.CarrierTime, ct);             // the call to the carrier
        await using var command = _database.CreateCommand("INSERT INTO labels (order_id, pod) VALUES ($1, $2) ON CONFLICT (order_id) DO UPDATE SET times = labels.times + 1");
        command.Parameters.Add(new() { Value = orderId });
        command.Parameters.Add(new() { Value = Environment.MachineName });
        await command.ExecuteNonQueryAsync(ct);
    }
}
