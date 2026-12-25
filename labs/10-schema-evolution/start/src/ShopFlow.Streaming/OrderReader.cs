using System.Buffers.Binary;
using Avro;
using Avro.Generic;
using Avro.IO;
using Confluent.SchemaRegistry;

namespace ShopFlow.Streaming;

/// <summary>These bytes will never work, however often we try.</summary>
public sealed class PoisonException(string message, Exception? inner = null) : Exception(message, inner);

public interface IOrderReader
{
    /// <exception cref="PoisonException">The event cannot be read, now or later.</exception>
    OrderEvent Read(byte[] value);
}

/// <summary>Bytes → Avro record → <see cref="OrderEvent"/>.</summary>
/// <param name="mine">The schema THIS consumer was built with (the reader schema).</param>
public sealed class OrderReader(ISchemaRegistryClient registry, RecordSchema mine) : IOrderReader
{
    private readonly Dictionary<int, GenericReader<GenericRecord>> _readers = [];

    public OrderEvent Read(byte[] value) => Upcaster.ToCurrent(ReadRecord(value));

    /// <summary>Avro data has no field names in it. It can only be read with the schema it was WRITTEN with, and that is in the registry.</summary>
    private GenericRecord ReadRecord(byte[] value)
    {
        // TODO Lab 10 (3): read the frame, then the data.
        //   - byte 0 is always 0, bytes 1-4 are the id of the schema (big endian), the Avro data starts at byte 5. Anything else: PoisonException
        //   - WriterSchema(id) asks the registry; the client caches the text. Keep one GenericReader<GenericRecord>(writer, mine) per id in _readers
        //   - broken data throws AvroException, IOException, OverflowException or IndexOutOfRangeException: turn them into a PoisonException
        //   - an unreachable registry throws HttpRequestException. Is that the fault of the event?
        throw new NotImplementedException("TODO Lab 10 (3)");
    }

    private Avro.Schema WriterSchema(int id)
    {
        try { return Avro.Schema.Parse(registry.GetSchemaAsync(id).GetAwaiter().GetResult().SchemaString); }
        catch (SchemaRegistryException e) when (e.Status == System.Net.HttpStatusCode.NotFound) { throw new PoisonException($"The registry does not know schema {id}", e); }
    }
}

/// <summary>Turns every shape the event ever had into the shape of today. The only place that knows about old versions.</summary>
public static class Upcaster
{
    public static OrderEvent ToCurrent(GenericRecord record) => new(
        Guid.Parse((string)record["eventId"]),
        (string)record["orderId"],
        (int)record["sequence"],
        Enum.Parse<OrderEventType>(((GenericEnum)record["type"]).Value),
        (string)record["country"],
        ToMoney(record["amount"]),
        new DateTimeOffset(DateTime.SpecifyKind((DateTime)record["occurredAt"], DateTimeKind.Utc)));

    private static Money ToMoney(object amount)
    {
        // TODO Lab 10 (4): the upcaster. The reader gives you either a long or a GenericRecord with "value" and "currency".
        //   Which currency did the old number have? Anything else is a PoisonException.
        throw new NotImplementedException("TODO Lab 10 (4)");
    }
}
