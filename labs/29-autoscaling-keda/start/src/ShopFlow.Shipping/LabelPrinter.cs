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
        // TODO Lab 29 (3): an autoscaler adds and removes pods all day, and this consumer was written for one pod that stays.
        //   - An order counts as done when it is read. It should count when its label is saved, so commit by hand, after saving.
        //   - When a partition goes to another pod: finish and commit first (SetPartitionsRevokedHandler).
        //   - When this pod stops: say goodbye with Close(). Until then Kafka keeps its partitions for 45 seconds.
        //   - GroupProtocol.Consumer moves only the partitions that have to move (Lab 09).
        var consumer = new ConsumerBuilder<string, string>(new ConsumerConfig
            {
                BootstrapServers = _options.Kafka,
                GroupId = _options.Group,
                AutoOffsetReset = AutoOffsetReset.Earliest,
            })
            .Build();

        consumer.Subscribe(_options.Topic);
        while (!ct.IsCancellationRequested)
        {
            ConsumeResult<string, string>? order = null;
            try { order = consumer.Consume(TimeSpan.FromMilliseconds(100)); }
            catch (ConsumeException e) when (!e.Error.IsFatal) { log.LogWarning("Consume: {Reason}", e.Error.Reason); }
            if (order is not null) _batch.Add(order);
            if (_batch.Count == BatchSize || order is null) FinishBatch(consumer);
        }
    }

    private void FinishBatch(IConsumer<string, string> consumer)
    {
        if (_batch.Count == 0) return;
        // One message per order, so the order inside of a batch does not matter here. If it does: group by key first.
        Parallel.ForEachAsync(_batch, new ParallelOptions { MaxDegreeOfParallelism = _options.Parallelism }, async (order, ct) => await Ship(order.Message.Key, ct)).GetAwaiter().GetResult();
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
