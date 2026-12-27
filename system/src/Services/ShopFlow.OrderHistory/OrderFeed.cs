using System.Diagnostics;
using System.Text;
using Confluent.Kafka;
using MongoDB.Driver;
using ShopFlow.ServiceDefaults.Telemetry;

namespace ShopFlow.OrderHistory;

/// <summary>
/// The log → MongoDB → commit. The commit comes last: a crash in between repeats the batch, and the store does not mind (Labs 09, 12).
/// </summary>
public sealed class OrderFeed(string kafka, string topic, string generation, OrderHistoryStore store, ILogger<OrderFeed> log) : BackgroundService
{
    private const int BatchSize = 500;
    private static readonly TimeSpan BatchWait = TimeSpan.FromMilliseconds(20);
    private readonly List<ConsumeResult<string, byte[]>> _batch = [];

    // Consume() blocks its thread, so the loop gets one of its own.
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await CreateIndexAsync(stoppingToken);
        await Task.Factory.StartNew(() => Run(stoppingToken), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    private async Task CreateIndexAsync(CancellationToken ct)
    {
        while (true)
        {
            try { await store.CreateIndexAsync(ct); return; }
            catch (Exception e) when (e is MongoException or TimeoutException) { log.LogWarning("MongoDB is not reachable yet: {Reason}", e.Message); }
            await Task.Delay(TimeSpan.FromSeconds(1), ct);
        }
    }

    private void Run(CancellationToken ct)
    {
        // The handlers run inside Consume() and Close(), on this same thread: no lock needed.
        using var consumer = new ConsumerBuilder<string, byte[]>(new ConsumerConfig
        {
            BootstrapServers = kafka,
            GroupId = ReadModelSettings.GroupOf(generation),
            GroupProtocol = GroupProtocol.Consumer,
            AutoOffsetReset = AutoOffsetReset.Earliest,   // a new generation starts with the first order ever
            EnableAutoCommit = false,                     // done means saved, and only we know when that is
        })
            .SetLogHandler((_, _) => { })                 // it reconnects by itself and writes a line for every try
            .SetErrorHandler((_, e) => { if (e.IsFatal) log.LogError("Kafka: {Reason}", e.Reason); })
            .SetPartitionsRevokedHandler((c, _) => { if (!TryFinishBatch(c)) _batch.Clear(); })   // the next owner reads it again
            .SetPartitionsLostHandler((_, _) => _batch.Clear())
            .Build();
        consumer.Subscribe(topic);
        try
        {
            while (!ct.IsCancellationRequested)
            {
                FillBatch(consumer, ct);
                // MongoDB is away: keep the batch and try again. Nothing is committed, nothing is lost, the lag grows.
                while (!ct.IsCancellationRequested && !TryFinishBatch(consumer)) ct.WaitHandle.WaitOne(TimeSpan.FromSeconds(1));
            }
        }
        finally { consumer.Close(); }
    }

    private void FillBatch(IConsumer<string, byte[]> consumer, CancellationToken ct)
    {
        var started = Stopwatch.StartNew();
        while (_batch.Count < BatchSize && !ct.IsCancellationRequested && (_batch.Count == 0 || started.Elapsed < BatchWait))
        {
            try
            {
                if (consumer.Consume(BatchWait) is not { } next) continue;
                if (_batch.Count == 0) started.Restart();
                _batch.Add(next);
            }
            catch (ConsumeException e) when (!e.Error.IsFatal) { log.LogWarning("Consume: {Reason}", e.Error.Reason); }
        }
    }

    private bool TryFinishBatch(IConsumer<string, byte[]> consumer)
    {
        if (_batch.Count == 0) return true;
        using var processing = MessageTrace.StartBatch(topic, [.. _batch.Select(TraceOf)]);
        try
        {
            List<OrderChanged> events = [];
            foreach (var message in _batch)
            {
                if (OrderChanged.TryRead(message.Message.Value, out var changed, out var problem)) { events.Add(changed); continue; }
                var position = $"{message.Topic}-{message.Partition.Value}:{message.Offset.Value}";
                store.ParkAsync(position, problem).GetAwaiter().GetResult();
                log.LogError("Cannot read the message at {Position}: {Problem}", position, problem);
            }
            store.SaveAsync(events).GetAwaiter().GetResult();
        }
        catch (Exception e) when (e is MongoException or TimeoutException)
        {
            log.LogWarning("{Count} events of {Generation} are not saved, trying again: {Reason}", _batch.Count, generation, e.Message);
            processing?.SetStatus(ActivityStatusCode.Error, e.Message);
            return false;
        }
        Commit(consumer);
        _batch.Clear();
        return true;
    }

    private static string? TraceOf(ConsumeResult<string, byte[]> message) =>
        message.Message.Headers is { } headers && headers.TryGetLastBytes(MessageTrace.Header, out var trace) ? Encoding.ASCII.GetString(trace) : null;

    /// <summary>
    /// Tried once, never repeated. Saved but not committed costs nothing: the events come again and change nothing. Repeating it here
    /// would be the end: after a long silence Kafka has removed us from the group, and only Consume() can bring us back in.
    /// </summary>
    private void Commit(IConsumer<string, byte[]> consumer)
    {
        // A committed offset is the NEXT message to read, hence the + 1.
        try { consumer.Commit(_batch.GroupBy(m => m.TopicPartition).Select(p => new TopicPartitionOffset(p.Key, p.Max(m => m.Offset.Value) + 1))); }
        catch (KafkaException e) { log.LogWarning("Saved, but not committed: {Reason}", e.Error.Reason); }
    }
}
