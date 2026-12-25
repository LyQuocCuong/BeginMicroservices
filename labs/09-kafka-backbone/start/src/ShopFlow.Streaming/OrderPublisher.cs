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

    // TODO Lab 09 (1): these settings are fast and unsafe. Change three things:
    //   - an event counts as stored only when ALL in-sync replicas have it, not just the leader
    //   - a retry after a lost answer must not write the event twice (one setting of the producer)
    //   - choose the partition like the Java client does, because Lab 11 adds a Java producer. See the enum Partitioner:
    //     which value is "functionally equivalent to the default partitioner in the Java Producer"?
    public static ProducerConfig Settings(string bootstrapServers) => new()
    {
        BootstrapServers = bootstrapServers,
        Acks = Acks.Leader,
        LingerMs = 5,                                   // wait up to 5 ms to fill a batch
        CompressionType = CompressionType.Lz4,
    };

    // TODO Lab 09 (2): a key per event spreads the work nicely, but "paid" and "placed" of one order land in different
    // partitions and may be read in the wrong sequence. Which field must share a partition? And why not the country?
    public static string KeyOf(OrderEvent e) => e.EventId.ToString();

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
