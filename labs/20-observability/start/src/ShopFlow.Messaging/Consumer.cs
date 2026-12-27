using System.Diagnostics;
using System.Text.Json;
using Confluent.Kafka;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ShopFlow.Telemetry;

namespace ShopFlow.Messaging;

/// <summary>Reads a topic one message at a time and commits after the work is done. The key of every message is the order id.</summary>
public abstract class Consumer<T>(KafkaSettings kafka, string topic, string group, int readers, ILogger log) : BackgroundService
{
    protected abstract Task HandleAsync(T message, CancellationToken ct);

    // Consume() blocks its thread, so each reader gets one of its own.
    protected override Task ExecuteAsync(CancellationToken ct) => Task.WhenAll(Enumerable.Range(0, readers).Select(_ =>
        Task.Factory.StartNew(() => Run(ct), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)));

    private void Run(CancellationToken ct)
    {
        using var consumer = new ConsumerBuilder<string, string>(new ConsumerConfig
        {
            BootstrapServers = kafka.Servers, GroupId = kafka.Name(group), GroupProtocol = GroupProtocol.Consumer,
            AutoOffsetReset = AutoOffsetReset.Earliest, EnableAutoCommit = false,
        }).SetLogHandler((_, _) => { }).SetErrorHandler((_, _) => { }).Build();
        consumer.Subscribe(kafka.Name(topic));
        try
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    if (consumer.Consume(TimeSpan.FromMilliseconds(100)) is not { } next) continue;
                    ProcessAsync(next.Message, ct).GetAwaiter().GetResult();
                    consumer.Commit(next);
                }
                catch (KafkaException e) when (!e.Error.IsFatal) { log.LogDebug("Kafka: {Reason}", e.Error.Reason); }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { }   // not committed: it comes again
            }
        }
        finally { consumer.Close(); }
    }

    private async Task ProcessAsync(Message<string, string> message, CancellationToken ct)
    {
        using var processing = MessageTrace.StartProcess(topic, message.Headers);
        using var scope = log.BeginOrder(message.Key);
        for (var attempt = 1; ; attempt++)
        {
            try { await HandleAsync(JsonSerializer.Deserialize<T>(message.Value, JsonSerializerOptions.Web)!, ct); return; }
            catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                if (attempt < 3) { await Task.Delay(TimeSpan.FromMilliseconds(200 * attempt), ct); continue; }
                // Without the status, the span looks fine and tail sampling may throw it away.
                processing?.SetStatus(ActivityStatusCode.Error, e.Message);
                log.LogError(e, "Gave up on a message of {Topic} after {Attempts} attempts", topic, attempt);
                return;   // a real service puts it in a dead-letter topic (Lab 10)
            }
        }
    }
}
