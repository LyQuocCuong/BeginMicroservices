using System.Globalization;
using System.Text;
using Confluent.Kafka;

namespace ShopFlow.Streaming;

/// <summary>Kafka has no dead-letter queue. This is an ordinary topic plus the discipline to use it.</summary>
public sealed class DeadLetters : IDisposable
{
    private readonly IProducer<string, byte[]> _producer;
    private readonly string _topic;
    private readonly string _group;

    public DeadLetters(string bootstrapServers, string topic, string group)
    {
        _producer = new ProducerBuilder<string, byte[]>(new ProducerConfig
        {
            BootstrapServers = bootstrapServers, Acks = Acks.All, EnableIdempotence = true, Partitioner = Partitioner.Murmur2Random, LingerMs = 0,
        }).SetLogHandler((_, _) => { }).Build();
        (_topic, _group) = (OrdersTopic.DeadLettersOf(topic, group), group);
    }

    /// <summary>Returns when the copy is stored safely. Only then may the caller move on. Throws when it is not.</summary>
    public void Send(ConsumeResult<string, byte[]> record, string reason, string message, int attempts) =>
        _producer.ProduceAsync(_topic, ToMessage(record, _group, reason, message, attempts)).GetAwaiter().GetResult();

    /// <summary>For a dead letter that failed again: to the end of the line, as it is.</summary>
    public void SendAgain(ConsumeResult<string, byte[]> deadLetter) => _producer.ProduceAsync(_topic, deadLetter.Message).GetAwaiter().GetResult();

    /// <summary>The value stays byte for byte the same: whoever repairs the event needs the original.</summary>
    public static Message<string, byte[]> ToMessage(ConsumeResult<string, byte[]> record, string group, string reason, string message, int attempts)
    {
        var headers = new Headers();
        foreach (var header in record.Message.Headers ?? []) headers.Add(header.Key, header.GetValueBytes());
        Add("dlq.topic", record.Topic);
        Add("dlq.partition", record.Partition.Value);
        Add("dlq.offset", record.Offset.Value);
        Add("dlq.group", group);
        Add("dlq.reason", reason);
        Add("dlq.message", message);
        Add("dlq.attempts", attempts);
        // Same key: the events of one order stay in one partition, in their order, here too.
        return new Message<string, byte[]> { Key = record.Message.Key, Value = record.Message.Value, Headers = headers };

        void Add(string name, object value) => headers.Add(name, Encoding.UTF8.GetBytes(Convert.ToString(value, CultureInfo.InvariantCulture)!));
    }

    public void Dispose() => _producer.Dispose();
}
