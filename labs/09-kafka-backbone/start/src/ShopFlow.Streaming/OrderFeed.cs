using System.Diagnostics;
using Confluent.Kafka;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ShopFlow.Streaming;

public enum CommitMoment { AfterSaving, BeforeSaving }

public sealed class FeedOptions
{
    public string BootstrapServers { get; set; } = "localhost:20901,localhost:20902,localhost:20903";
    public string Topic { get; set; } = OrdersTopic.Name;
    /// <summary>One group = one team with its own position. The version changes when the team wants to start over.</summary>
    public string GroupId { get; set; } = "analytics.v1";
    public string? Database { get; set; }
    public int BatchSize { get; set; } = 200;
    public TimeSpan BatchWait { get; set; } = TimeSpan.FromMilliseconds(200);
    /// <summary>Extra time per event, to play a slow team.</summary>
    public TimeSpan WorkPerEvent { get; set; }
    /// <summary><see cref="CommitMoment.BeforeSaving"/> exists only for Break 1.</summary>
    public CommitMoment Commit { get; set; } = CommitMoment.AfterSaving;
    /// <summary>The KIP-848 protocol: the broker assigns the partitions. The client still defaults to Classic.</summary>
    public GroupProtocol Protocol { get; set; } = GroupProtocol.Consumer;

    public ConsumerConfig ToConsumerConfig() => new()
    {
        BootstrapServers = BootstrapServers,
        GroupId = GroupId,
        GroupProtocol = Protocol,
        AutoOffsetReset = AutoOffsetReset.Earliest,     // a new group starts with the oldest event, not with "now"
        EnableAutoCommit = false,                       // WE decide when an event counts as done
    };
}

/// <summary>Reads the topic in batches, saves each batch, and tells Kafka how far it got.</summary>
public sealed class OrderFeed(FeedOptions options, SalesStore store, ILogger<OrderFeed> log) : BackgroundService
{
    private readonly List<ConsumeResult<string, byte[]>> _batch = [];

    /// <summary>How many partitions this consumer has right now.</summary>
    public int Assigned { get; private set; }
    /// <summary>Read from Kafka, not saved yet.</summary>
    public int Unsaved => _batch.Count;

    // Consume() blocks its thread, so the loop gets one of its own.
    protected override Task ExecuteAsync(CancellationToken ct) =>
        Task.Factory.StartNew(() => Run(ct), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private void Run(CancellationToken ct)
    {
        // The handlers run inside Consume() and Close(), on this same thread: no lock needed.
        using var consumer = new ConsumerBuilder<string, byte[]>(options.ToConsumerConfig())
            .SetPartitionsAssignedHandler((c, added) =>
            {
                Assigned = c.Assignment.Count + added.Count;
                log.LogInformation("Got partitions {Partitions}", string.Join(',', added.Select(p => p.Partition.Value)));
            })
            .SetPartitionsRevokedHandler((c, revoked) =>
            {
                // TODO Lab 09 (5): _batch may hold events of these partitions that are neither saved nor committed. The next owner
                // starts at our last commit and processes them too. What must happen before we let go?
                Assigned = c.Assignment.Count - revoked.Count;
                log.LogInformation("Gave back partitions {Partitions}", string.Join(',', revoked.Select(p => p.Partition.Value)));
            })
            .SetPartitionsLostHandler((_, _) => { _batch.Clear(); Assigned = 0; })   // too late: somebody else has them already
            .Build();

        consumer.Subscribe(options.Topic);
        try
        {
            while (!ct.IsCancellationRequested)
            {
                FillBatch(consumer, ct);
                if (!ct.IsCancellationRequested) FinishBatch(consumer);
            }
        }
        catch
        {
            _batch.Clear();                             // not saved and not committed: it will be read again after a restart
            throw;
        }
        finally { consumer.Close(); }                   // also calls the revoked handler
    }

    private void FillBatch(IConsumer<string, byte[]> consumer, CancellationToken ct)
    {
        var started = Stopwatch.StartNew();
        while (_batch.Count < options.BatchSize && !ct.IsCancellationRequested && (_batch.Count == 0 || started.Elapsed < options.BatchWait))
        {
            try
            {
                if (consumer.Consume(TimeSpan.FromMilliseconds(50)) is { } next) _batch.Add(next);
            }
            catch (ConsumeException e) when (!e.Error.IsFatal) { log.LogWarning("Consume: {Reason}", e.Error.Reason); }
        }
    }

    private void FinishBatch(IConsumer<string, byte[]> consumer)
    {
        if (_batch.Count == 0) return;

        // TODO Lab 09 (4): when this process dies between Commit and Save, the batch is gone: Kafka believes it is done.
        // Choose the moment of the commit by options.Commit. AfterSaving is what we want; keep BeforeSaving for Break 1.
        Commit(consumer);
        if (options.WorkPerEvent > TimeSpan.Zero) Thread.Sleep(options.WorkPerEvent * _batch.Count);
        store.Save([.. _batch.Select(r => OrderEvent.FromBytes(r.Message.Value))]);
        _batch.Clear();
    }

    private void Commit(IConsumer<string, byte[]> consumer)
    {
        // A committed offset is the NEXT event to read, hence the + 1.
        var next = _batch.GroupBy(r => r.TopicPartition).Select(p => new TopicPartitionOffset(p.Key, p.Max(r => r.Offset.Value) + 1));
        try { consumer.Commit(next); }
        catch (KafkaException e) { log.LogWarning("Commit: {Reason}", e.Error.Reason); }
    }
}
