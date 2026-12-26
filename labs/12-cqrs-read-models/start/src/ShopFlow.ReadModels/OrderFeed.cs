using System.Diagnostics;
using Confluent.Kafka;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ShopFlow.ReadModels;

/// <summary>
/// orders.v1 → MongoDB → Elasticsearch → commit. The commit comes last, so a crash anywhere repeats the batch, and both stores accept
/// a repeated batch without harm. The loop itself is the one of Lab 09.
/// </summary>
public sealed class OrderFeed(ReadModelSet models, string generation, ILogger log) : BackgroundService
{
    private const int BatchSize = 500;
    private static readonly TimeSpan BatchWait = TimeSpan.FromMilliseconds(20);

    private readonly List<ConsumeResult<string, byte[]>> _batch = [];
    private readonly OrderHistoryStore _store = models.Store(generation);
    private readonly SupportIndex _index = models.Index(generation);

    // Consume() blocks its thread, so the loop gets one of its own.
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await models.CreateAsync(generation, ct);
        await Task.Factory.StartNew(() => Run(ct), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    private void Run(CancellationToken ct)
    {
        using var consumer = new ConsumerBuilder<string, byte[]>(new ConsumerConfig
        {
            BootstrapServers = models.Options.BootstrapServers,
            GroupId = models.Group(generation),
            GroupProtocol = GroupProtocol.Consumer,
            AutoOffsetReset = AutoOffsetReset.Earliest,     // a new generation starts with the first event
            EnableAutoCommit = false,
        })
            .SetPartitionsRevokedHandler((c, _) => TryFinishBatch(c))
            .SetPartitionsLostHandler((_, _) => _batch.Clear())
            .Build();
        consumer.Subscribe(models.Options.Topic);
        try
        {
            while (!ct.IsCancellationRequested)
            {
                FillBatch(consumer, ct);
                // MongoDB or Elasticsearch is down: keep the batch and try again. Nothing is committed, nothing is lost, the lag grows.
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
                if (consumer.Consume(TimeSpan.FromMilliseconds(20)) is not { } next) continue;
                if (_batch.Count == 0) started.Restart();
                _batch.Add(next);
            }
            catch (ConsumeException e) when (!e.Error.IsFatal) { log.LogWarning("Consume: {Reason}", e.Error.Reason); }
        }
    }

    private bool TryFinishBatch(IConsumer<string, byte[]> consumer)
    {
        if (_batch.Count == 0) return true;
        try
        {
            var views = _store.SaveAsync([.. _batch.Select(r => OrderEvent.FromBytes(r.Message.Value))]).GetAwaiter().GetResult();
            _index.SaveAsync(views).GetAwaiter().GetResult();
        }
        catch (Exception e)
        {
            log.LogWarning("{Count} events of {Generation} not saved, will try again: {Reason}", _batch.Count, generation, e.Message);
            return false;
        }
        Commit(consumer);
        _batch.Clear();
        return true;
    }

    /// <summary>
    /// Tried once. Saved but not committed costs nothing: the events come again and change nothing. Trying it for ever would be the end:
    /// after a long silence Kafka has removed us from the group, and only Consume() brings us back in.
    /// </summary>
    private void Commit(IConsumer<string, byte[]> consumer)
    {
        try { consumer.Commit(_batch.GroupBy(r => r.TopicPartition).Select(p => new TopicPartitionOffset(p.Key, p.Max(r => r.Offset.Value) + 1))); }
        catch (KafkaException e) { log.LogWarning("Saved, but not committed: {Reason}", e.Error.Reason); }
    }
}
