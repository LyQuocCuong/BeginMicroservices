using System.Diagnostics;
using Confluent.Kafka;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ShopFlow.Streaming;

public enum OnPoison
{
    /// <summary>Crash. After the restart the same event is waiting: the partition is stuck. Only for Break 1.</summary>
    Stop,
    /// <summary>Put the event aside and go on, also with later events of the same order.</summary>
    DeadLetter,
    /// <summary>Put the event aside, and every later event of the same order too, until it is repaired.</summary>
    ParkOrder,
}

public sealed class ConsumerOptions
{
    public string BootstrapServers { get; set; } = "localhost:21001";
    public string Registry { get; set; } = "http://localhost:21080/apis/ccompat/v7";
    public string Topic { get; set; } = OrdersTopic.Name;
    public string GroupId { get; set; } = "billing.v1";
    /// <summary>The version of the schema this consumer is built with: 1 = the program of last month.</summary>
    public int SchemaVersion { get; set; } = 2;
    public OnPoison OnPoison { get; set; } = OnPoison.ParkOrder;
    /// <summary>For errors that we cannot classify.</summary>
    public int MaxAttempts { get; set; } = 3;
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromMilliseconds(200);
}

/// <summary>
/// Books order events. Kafka cannot skip or requeue a single event: a consumer that cannot finish event 41 never gets to 42.
/// So every event must END somewhere: in the ledger, or in the dead-letter topic.
/// </summary>
public sealed class OrderConsumer(ConsumerOptions options, IOrderReader reader, Ledger ledger, DeadLetters deadLetters, ILogger<OrderConsumer> log) : BackgroundService
{
    /// <summary>How many partitions this consumer has right now.</summary>
    public int Assigned { get; private set; }

    // Consume() blocks its thread, so the loop gets one of its own.
    protected override Task ExecuteAsync(CancellationToken ct) =>
        Task.Factory.StartNew(() => Run(ct), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private void Run(CancellationToken ct)
    {
        using var consumer = new ConsumerBuilder<string, byte[]>(new ConsumerConfig
        {
            BootstrapServers = options.BootstrapServers,
            GroupId = options.GroupId,
            GroupProtocol = GroupProtocol.Consumer,
            AutoOffsetReset = AutoOffsetReset.Earliest,
            // The client commits every half second, but only what we marked as done with StoreOffset.
            EnableAutoCommit = true,
            EnableAutoOffsetStore = false,
            AutoCommitIntervalMs = 500,
        }).SetLogHandler((_, _) => { })
          .SetPartitionsAssignedHandler((c, added) => { Assigned = c.Assignment.Count + added.Count; })
          .SetPartitionsRevokedHandler((c, gone) => { Assigned = c.Assignment.Count - gone.Count; })
          .Build();

        consumer.Subscribe(options.Topic);
        try
        {
            while (!ct.IsCancellationRequested)
            {
                ConsumeResult<string, byte[]>? record;
                try { record = consumer.Consume(TimeSpan.FromMilliseconds(100)); }
                catch (ConsumeException e) when (!e.Error.IsFatal) { log.LogWarning("Consume: {Reason}", e.Error.Reason); continue; }
                if (record is null || !Finish(consumer, record, ct)) continue;
                try { consumer.StoreOffset(record); }
                // The partition went to somebody else meanwhile: he reads the event again, the ledger ignores it.
                catch (KafkaException e) { log.LogWarning("Store offset: {Reason}", e.Error.Reason); }
            }
        }
        finally { consumer.Close(); }       // commits what is done, leaves the group
    }

    /// <returns>True when the event has found its end. False when it is not ours any more, or we are stopping.</returns>
    private bool Finish(IConsumer<string, byte[]> consumer, ConsumeResult<string, byte[]> record, CancellationToken ct)
    {
        if (options.OnPoison == OnPoison.ParkOrder && ledger.IsParked(record.Message.Key))
        {
            deadLetters.Send(record, "OrderParked", "An earlier event of this order is waiting for repair", attempts: 0);
            return true;
        }

        for (var (attempt, outage) = (1, 0); ;)
        {
            try
            {
                ledger.Book(reader.Read(record.Message.Value));
                return true;
            }
            catch (Exception e) when (IsOutage(e))
            {
                // The next event would fail as well. Dead letters would only empty the whole topic into the wrong place. Wait.
                log.LogWarning("Outage: {Message}", e.Message);
                if (!Wait(consumer, record, options.RetryDelay * Math.Min(1 << outage++, 32), ct)) return false;
            }
            catch (Exception e) when (options.OnPoison != OnPoison.Stop)
            {
                if (e is not PoisonException && attempt++ < options.MaxAttempts)
                {
                    if (!Wait(consumer, record, options.RetryDelay, ct)) return false;
                    continue;
                }
                log.LogError("Dead letter: {Position} {Message}", record.TopicPartitionOffset, e.InnerException?.Message ?? e.Message);
                deadLetters.Send(record, e.GetType().Name, e.Message, e is PoisonException ? 1 : options.MaxAttempts);
                if (options.OnPoison == OnPoison.ParkOrder) ledger.Park(record.Message.Key);
                return true;
            }
        }
    }

    /// <summary>Something around us is broken, not the event. (SchemaRegistryException is an HttpRequestException too.)</summary>
    public static bool IsOutage(Exception e) => e is HttpRequestException or TimeoutException or SqliteException { SqliteErrorCode: 5 or 6 };      // busy, locked

    /// <summary>Waits without leaving the group: a consumer that does not call Consume() for 5 minutes loses its partitions.</summary>
    private static bool Wait(IConsumer<string, byte[]> consumer, ConsumeResult<string, byte[]> record, TimeSpan delay, CancellationToken ct)
    {
        var clock = Stopwatch.StartNew();
        consumer.Pause(consumer.Assignment);
        while (clock.Elapsed < delay && !ct.IsCancellationRequested)
            if (consumer.Consume(TimeSpan.FromMilliseconds(20)) is { } early)       // from a partition we got just now, not paused yet
            {
                consumer.Pause([early.TopicPartition]);
                consumer.Seek(early.TopicPartitionOffset);
            }
        consumer.Resume(consumer.Assignment);
        return !ct.IsCancellationRequested && consumer.Assignment.Contains(record.TopicPartition);
    }
}
