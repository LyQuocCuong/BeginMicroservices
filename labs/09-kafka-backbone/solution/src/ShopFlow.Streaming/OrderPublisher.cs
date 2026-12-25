using Confluent.Kafka;

namespace ShopFlow.Streaming;

/// <summary>Writes order events to a topic.</summary>
public sealed class OrderPublisher : IDisposable
{
    private readonly IProducer<string, byte[]> _producer;
    private readonly string _topic;
    private readonly Func<OrderEvent, string> _key;

    public OrderPublisher(ProducerConfig config, string topic = OrdersTopic.Name, Func<OrderEvent, string>? key = null)
    {
        _producer = new ProducerBuilder<string, byte[]>(config).SetLogHandler((_, _) => { }).Build();
        (_topic, _key) = (topic, key ?? KeyOf);
    }

    public static ProducerConfig Settings(string bootstrapServers) => new()
    {
        BootstrapServers = bootstrapServers,
        Acks = Acks.All,                                // answer only when every in-sync replica has the event
        EnableIdempotence = true,                       // a retry after a lost answer does not write the event twice
        Partitioner = Partitioner.Murmur2Random,        // the default of the Java client; the .NET default is CRC32
        LingerMs = 5,                                   // wait up to 5 ms to fill a batch
        CompressionType = CompressionType.Lz4,
    };

    /// <summary>Same key → same partition → same order. So the key is the thing whose events must stay in order.</summary>
    public static string KeyOf(OrderEvent e) => e.OrderId;

    /// <summary>Completes when the event is stored safely. Throws when Kafka did not confirm it in time.</summary>
    public Task<DeliveryResult<string, byte[]>> PublishAsync(OrderEvent e, CancellationToken ct = default) =>
        _producer.ProduceAsync(_topic, ToMessage(e), ct);

    /// <summary>For high volume: returns at once, <paramref name="onReport"/> tells how it ended.</summary>
    public void Publish(OrderEvent e, Action<DeliveryReport<string, byte[]>>? onReport = null)
    {
        while (true)
        {
            try { _producer.Produce(_topic, ToMessage(e), onReport); return; }
            catch (ProduceException<string, byte[]> full) when (full.Error.Code == ErrorCode.Local_QueueFull) { _producer.Poll(TimeSpan.FromMilliseconds(50)); }
        }
    }

    public void Flush(CancellationToken ct = default) => _producer.Flush(ct);
    public void Dispose() => _producer.Dispose();

    private Message<string, byte[]> ToMessage(OrderEvent e) => new()
    {
        Key = _key(e),
        Value = e.ToBytes(),
        Timestamp = new Timestamp(e.OccurredAt),        // replay "from 1 December" uses this, not the arrival time
        Headers = new Headers { { "type", System.Text.Encoding.UTF8.GetBytes(e.Type.ToString()) } },
    };
}
