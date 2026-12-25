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
        // TODO Lab 10 (5): build the dead letter.
        //   - same key (why does that matter?), same value byte for byte, and the headers the event already had
        //   - plus dlq.topic, dlq.partition, dlq.offset, dlq.group, dlq.reason, dlq.message, dlq.attempts as UTF-8 text:
        //     tomorrow somebody must find the original and the cause without your log file
        throw new NotImplementedException("TODO Lab 10 (5)");
    }

    public void Dispose() => _producer.Dispose();
}
