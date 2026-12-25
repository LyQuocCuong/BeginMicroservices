using Avro;
using Avro.Generic;
using Confluent.Kafka;
using Confluent.SchemaRegistry;
using Confluent.SchemaRegistry.Serdes;

namespace ShopFlow.Streaming;

/// <summary>Writes order events with ONE version of the schema. That version must already be in the registry.</summary>
public sealed class OrderPublisher : IDisposable
{
    private readonly IProducer<string, byte[]> _producer;
    private readonly AvroSerializer<GenericRecord> _serializer;
    private readonly string _topic;
    private readonly RecordSchema _schema;

    public OrderPublisher(string bootstrapServers, ISchemaRegistryClient registry, string topic, RecordSchema schema)
    {
        _producer = new ProducerBuilder<string, byte[]>(new ProducerConfig      // same settings as in Lab 09
        {
            BootstrapServers = bootstrapServers,
            Acks = Acks.All,
            EnableIdempotence = true,
            Partitioner = Partitioner.Murmur2Random,
            LingerMs = 5,
            CompressionType = CompressionType.Lz4,
        }).SetLogHandler((_, _) => { }).Build();
        // The default is AutoRegisterSchemas = true: then the service that starts first decides about the contract, not the review.
        _serializer = new AvroSerializer<GenericRecord>(registry, new AvroSerializerConfig { AutoRegisterSchemas = false });
        (_topic, _schema) = (topic, schema);
    }

    /// <summary>Completes when the event is stored safely.</summary>
    public async Task<DeliveryResult<string, byte[]>> PublishAsync(OrderEvent e, CancellationToken ct = default) =>
        await _producer.ProduceAsync(_topic, Message(e.OrderId, await SerializeAsync(e)), ct);

    /// <summary>For high volume: returns when the event is in the buffer. <see cref="Flush"/> waits for the rest.</summary>
    public async Task EnqueueAsync(OrderEvent e)
    {
        var message = Message(e.OrderId, await SerializeAsync(e));
        while (true)
        {
            try { _producer.Produce(_topic, message, r => { if (r.Error.IsError) throw new KafkaException(r.Error); }); return; }
            catch (ProduceException<string, byte[]> full) when (full.Error.Code == ErrorCode.Local_QueueFull) { _producer.Poll(TimeSpan.FromMilliseconds(50)); }
        }
    }

    /// <summary>Any bytes, without a schema. This is how poison gets into a topic: Kafka itself never looks at the value.</summary>
    public Task<DeliveryResult<string, byte[]>> PublishRawAsync(string key, byte[] value, CancellationToken ct = default) =>
        _producer.ProduceAsync(_topic, Message(key, value), ct);

    /// <summary>One zero byte, four bytes with the id of the schema, then the Avro data.</summary>
    public Task<byte[]> SerializeAsync(OrderEvent e) =>
        _serializer.SerializeAsync(ToRecord(e, _schema), new SerializationContext(MessageComponentType.Value, _topic));

    public void Flush() => _producer.Flush();
    public void Dispose() => _producer.Dispose();

    private static Message<string, byte[]> Message(string key, byte[] value) => new() { Key = key, Value = value };

    public static GenericRecord ToRecord(OrderEvent e, RecordSchema schema)
    {
        var record = new GenericRecord(schema);
        record.Add("eventId", e.EventId.ToString());
        record.Add("orderId", e.OrderId);
        record.Add("sequence", e.Sequence);
        record.Add("type", new GenericEnum((EnumSchema)schema["type"].Schema, e.Type.ToString()));
        record.Add("country", e.Country);
        record.Add("amount", ToAmount(e.Amount, schema["amount"].Schema));
        record.Add("occurredAt", e.OccurredAt.UtcDateTime);
        return record;
    }

    private static object ToAmount(Money amount, Avro.Schema type)
    {
        if (type is UnionSchema union) type = union.Schemas.First(s => s is RecordSchema);
        if (type is not RecordSchema money)
            return amount.Currency == "VND" ? amount.Value : throw new InvalidOperationException($"Version 1 has no place for the currency {amount.Currency}");
        var record = new GenericRecord(money);
        record.Add("value", amount.Value);
        record.Add("currency", amount.Currency);
        return record;
    }
}
