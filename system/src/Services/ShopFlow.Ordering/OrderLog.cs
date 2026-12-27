using System.Text;
using System.Text.Json;
using Confluent.Kafka;
using Confluent.Kafka.Admin;
using ShopFlow.Messaging;
using ShopFlow.ServiceDefaults.Telemetry;

namespace ShopFlow.Ordering;

public sealed class OrderLogSettings
{
    /// <summary>Never change it later: the order of the events of one order depends on it (Lab 09). More needed = topic orders.v2.</summary>
    public int Partitions { get; set; } = 6;
    /// <summary>One broker on a laptop. Production: 3, with min.insync.replicas=2.</summary>
    public short ReplicationFactor { get; set; } = 1;
}

/// <summary>The topic <c>orders.v1</c>. The contract is contracts/shopflow.asyncapi.yaml. Nobody waits for it: see Program.cs.</summary>
public sealed class OrderLog(IProducer<string, byte[]> producer)
{
    public const string Topic = "orders.v1";
    private const string EventType = "com.shopflow.ordering.order-changed.v1";

    /// <summary>Completes when Kafka has stored the event, throws after 10 seconds without an answer.</summary>
    public async Task AppendAsync(Guid eventId, OrderChanged changed, CancellationToken ct)
    {
        using var sending = MessageTrace.StartSend(Topic);
        ServiceTelemetry.ThisIsAbout(changed.OrderId);
        var message = Message(eventId, changed);
        // Not part of the event: who reads the log in a year does not need it. Null when nobody records traces.
        if (sending?.Id is { } trace) message.Headers.Add(MessageTrace.Header, Encoding.ASCII.GetBytes(trace));
        await producer.ProduceAsync(Topic, message, ct);
    }

    private static Message<string, byte[]> Message(Guid eventId, OrderChanged changed) => new()
    {
        Key = changed.OrderId.ToString(),   // same key, same partition: the events of one order stay in order
        Value = JsonSerializer.SerializeToUtf8Bytes(new
        {
            specversion = "1.0", id = eventId, source = "ordering", type = EventType, time = changed.ChangedAt, datacontenttype = "application/json", data = changed,
        }, ServiceMessaging.Json),
        Headers = new Headers { { "content-type", Encoding.UTF8.GetBytes("application/cloudevents+json") } },
        Timestamp = new Timestamp(changed.ChangedAt),   // "replay from 1 December" means the order, not the moment of the append
    };
}

/// <summary>Creates the topic, and keeps trying while Kafka is away. Ordering is "ready" without it.</summary>
public sealed class OrderLogTopic(IAdminClient admin, OrderLogSettings settings, ILogger<OrderLogTopic> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!await CreatedAsync(stoppingToken)) await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
    }

    private async Task<bool> CreatedAsync(CancellationToken ct)
    {
        try
        {
            await admin.CreateTopicsAsync([new TopicSpecification
            {
                Name = OrderLog.Topic, NumPartitions = settings.Partitions, ReplicationFactor = settings.ReplicationFactor,
                // For ever: OrderHistory is rebuilt from here. No compaction: it keeps the LAST event of a key, and after a retry that can be an older version.
                Configs = new() { ["retention.ms"] = "-1", ["cleanup.policy"] = "delete" },
            }], new CreateTopicsOptions { RequestTimeout = TimeSpan.FromSeconds(5) }).WaitAsync(ct);   // the client itself cannot be cancelled
            return true;
        }
        catch (CreateTopicsException e) when (e.Results.All(r => r.Error.Code == ErrorCode.TopicAlreadyExists)) { return true; }
        catch (KafkaException e)
        {
            log.LogWarning("Kafka does not answer yet, orders are taken without it: {Reason}", e.Error.Reason);
            return false;
        }
    }
}

public static class OrderLogSetup
{
    public static void AddOrderLog(this WebApplicationBuilder builder)
    {
        var kafka = builder.Configuration.GetConnectionString("kafka")
            ?? throw new InvalidOperationException("ConnectionStrings:kafka is not configured. Start the system with the AppHost, or set ConnectionStrings__kafka.");
        builder.Services.AddSingleton(builder.Configuration.GetSection("OrderLog").Get<OrderLogSettings>() ?? new OrderLogSettings());
        // The clients reconnect by themselves and write a line to the console for every try. Errors reach us as exceptions.
        builder.Services.AddSingleton(_ => new ProducerBuilder<string, byte[]>(new ProducerConfig
        {
            BootstrapServers = kafka,
            Acks = Acks.All,                          // stored on every in-sync replica
            EnableIdempotence = true,                 // a retry of the client does not write twice
            Partitioner = Partitioner.Murmur2Random,  // like the Java clients: the same key goes to the same partition for everybody
            LingerMs = 5,
            CompressionType = CompressionType.Lz4,
            MessageTimeoutMs = 10_000,                // then the event goes back to the outbox tables; the default is 5 minutes
        }).SetLogHandler((_, _) => { }).Build());
        builder.Services.AddSingleton(_ => new AdminClientBuilder(new AdminClientConfig { BootstrapServers = kafka }).SetLogHandler((_, _) => { }).Build());
        builder.Services.AddSingleton<OrderLog>();
        builder.Services.AddHostedService<OrderLogTopic>();
    }
}
