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
        if (value is not [0, _, _, _, _, ..]) throw new PoisonException("No schema id at the start of the value");
        var id = BinaryPrimitives.ReadInt32BigEndian(value.AsSpan(1));
        try
        {
            // Avro compares the two schemas here: missing fields get their default, unknown fields are skipped.
            if (!_readers.TryGetValue(id, out var reader))
                _readers[id] = reader = new GenericReader<GenericRecord>(WriterSchema(id), mine);
            using var data = new MemoryStream(value, 5, value.Length - 5);
            return reader.Read(null!, new BinaryDecoder(data));
        }
        // An unreachable registry (HttpRequestException) is not the fault of the event: let that one through.
        catch (Exception e) when (e is AvroException or IOException or OverflowException or IndexOutOfRangeException)
        {
            throw new PoisonException($"Data of schema {id} cannot be read with the schema of this consumer ({e.GetType().Name})", e);
        }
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

    private static Money ToMoney(object amount) => amount switch
    {
        long dong => new Money(dong, "VND"),            // before v2 the shop sold only in Vietnam
        GenericRecord money => new Money((long)money["value"], (string)money["currency"]),
        _ => throw new PoisonException($"amount is a {amount.GetType().Name}"),
    };
}
