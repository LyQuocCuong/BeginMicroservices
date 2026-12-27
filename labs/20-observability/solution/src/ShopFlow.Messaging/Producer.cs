using System.Text.Json;
using Confluent.Kafka;
using Confluent.Kafka.Admin;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ShopFlow.Telemetry;

namespace ShopFlow.Messaging;

public sealed class Producer(KafkaSettings kafka) : IDisposable
{
    private readonly IProducer<string, string> _producer = new ProducerBuilder<string, string>(new ProducerConfig
    {
        BootstrapServers = kafka.Servers, Acks = Acks.All, EnableIdempotence = true, LingerMs = 5, MessageTimeoutMs = 10_000,
    }).SetLogHandler((_, _) => { }).Build();

    /// <param name="traceParent">Whose trace this message belongs to.</param>
    public async Task SendAsync(string topic, string key, string body, string? traceParent, CancellationToken ct)
    {
        using var sending = MessageTrace.StartSend(topic, traceParent);
        sending?.SetTag(OrderScope.OrderId, key);
        var headers = new Headers();
        MessageTrace.Inject(sending, headers);
        await _producer.ProduceAsync(kafka.Name(topic), new Message<string, string> { Key = key, Value = body, Headers = headers }, ct);
    }

    public Task SendAsync<T>(string topic, string key, T message, string? traceParent, CancellationToken ct) =>
        SendAsync(topic, key, JsonSerializer.Serialize(message, JsonSerializerOptions.Web), traceParent, ct);

    public void Dispose() => _producer.Dispose();
}

/// <summary>Creates the topics, and keeps trying while Kafka is not up yet.</summary>
public sealed class TopicSetup(KafkaSettings kafka, ILogger<TopicSetup> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = kafka.Servers }).SetLogHandler((_, _) => { }).Build();
        while (true)
        {
            try
            {
                await admin.CreateTopicsAsync(new[] { Topics.Orders, Topics.Payments }.Select(topic =>
                    new TopicSpecification { Name = kafka.Name(topic), NumPartitions = Topics.Partitions, ReplicationFactor = 1 })).WaitAsync(ct);
                return;
            }
            catch (CreateTopicsException e) when (e.Results.All(r => r.Error.Code is ErrorCode.TopicAlreadyExists or ErrorCode.NoError)) { return; }
            catch (KafkaException e) { log.LogWarning("Kafka is not ready yet: {Reason}", e.Error.Reason); }
            await Task.Delay(TimeSpan.FromSeconds(1), ct);
        }
    }
}
