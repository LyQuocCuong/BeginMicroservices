using Confluent.Kafka;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ShopFlow.Cdc;

namespace ShopFlow.WarehouseAdapter;

public sealed record AdapterOptions(string Kafka, string RawTopic = "legacy.public.shp_dlv", string Topic = Topics.Shipments, string Group = "warehouse-adapter.v1");

/// <summary>Raw row changes in, business events out. An event is sent and confirmed before its input counts as done.</summary>
public sealed class AdapterWorker(AdapterOptions options, ILogger<AdapterWorker> log) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken ct) =>
        Task.Factory.StartNew(() => Run(ct), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private void Run(CancellationToken ct)
    {
        using var producer = new ProducerBuilder<string, string>(Topics.Producer(options.Kafka)).Build();
        using var consumer = new ConsumerBuilder<Ignore, string?>(new ConsumerConfig
        {
            BootstrapServers = options.Kafka, GroupId = options.Group, AutoOffsetReset = AutoOffsetReset.Earliest, EnableAutoCommit = false,
            TopicMetadataRefreshIntervalMs = 2000,      // Connect creates the raw topic with the first row: notice it soon
        }).SetLogHandler((_, _) => { }).Build();
        consumer.Subscribe(options.RawTopic);
        try
        {
            while (!ct.IsCancellationRequested)
            {
                ConsumeResult<Ignore, string?>? change;
                try { change = consumer.Consume(TimeSpan.FromMilliseconds(100)); }
                catch (ConsumeException e) when (e.Error.Code == ErrorCode.UnknownTopicOrPart) { continue; }
                if (change is null) continue;

                // A LegacyContractException ends the worker on purpose, with the offset NOT committed: after the fix it reads this row again.
                if (ShipmentTranslator.Translate(change.Message.Value) is { } shipment)
                {
                    producer.ProduceAsync(options.Topic, new Message<string, string> { Key = shipment.OrderId, Value = shipment.ToJson() }, ct).GetAwaiter().GetResult();
                    log.LogInformation("{Type} for order {OrderId}", shipment.Type, shipment.OrderId);
                }
                consumer.Commit(change);
            }
        }
        catch (OperationCanceledException) { }
        finally { consumer.Close(); }
    }
}
