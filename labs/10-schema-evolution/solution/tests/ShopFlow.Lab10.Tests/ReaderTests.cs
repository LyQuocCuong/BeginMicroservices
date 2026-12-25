using System.Buffers.Binary;
using System.Text;
using Avro.Generic;
using Confluent.Kafka;
using Confluent.SchemaRegistry;
using Confluent.SchemaRegistry.Serdes;
using ShopFlow.Streaming;

namespace ShopFlow.Lab10.Tests;

public sealed class ReaderTests(LabFixture lab) : LabTest(lab)
{
    [Fact]
    public async Task An_old_event_becomes_an_event_of_today()
    {
        var old = Event("SO-1", 1, 250_000);
        var bytes = await Publisher(OrderSchemas.V1).SerializeAsync(old);

        Reader(OrderSchemas.V2).Read(bytes).ShouldBe(old);      // 250000 → 250000 VND
    }

    [Fact]
    public async Task A_new_event_keeps_its_currency()
    {
        await RegisterAsync(OrderSchemas.Text("order-event.v2.avsc"));
        var abroad = Event("SO-1", 1, 1_250, "SGD");

        Reader(OrderSchemas.V2).Read(await Publisher(OrderSchemas.V2).SerializeAsync(abroad)).ShouldBe(abroad);
    }

    [Fact]
    public async Task Break_the_consumer_of_last_month_cannot_read_an_object()
    {
        await RegisterSwapWithoutChecksAsync();
        var bytes = await Publisher(OrderSchemas.V2Swap).SerializeAsync(Event("SO-1", 1));

        Should.Throw<PoisonException>(() => Reader(OrderSchemas.V1).Read(bytes));
    }

    [Fact]
    public async Task Fix_the_new_consumer_reads_even_the_schema_of_that_night()
    {
        await RegisterSwapWithoutChecksAsync();
        var e = Event("SO-1", 1, 1_250, "SGD");

        Reader(OrderSchemas.V2).Read(await Publisher(OrderSchemas.V2Swap).SerializeAsync(e)).ShouldBe(e);
    }

    [Theory]
    [InlineData("json")]
    [InlineData("empty")]
    [InlineData("cut off")]
    [InlineData("unknown schema")]
    public async Task Bytes_that_can_never_be_read_are_poison(string kind)
    {
        var good = await Publisher(OrderSchemas.V1).SerializeAsync(Event("SO-1", 1));
        byte[] bad = kind switch
        {
            "json" => Encoding.UTF8.GetBytes("""{"orderId":"SO-1"}"""),
            "empty" => [],
            "cut off" => good[..20],
            _ => [.. good],
        };
        if (kind == "unknown schema") BinaryPrimitives.WriteInt32BigEndian(bad.AsSpan(1), 999_999);

        Should.Throw<PoisonException>(() => Reader(OrderSchemas.V2).Read(bad));
    }

    [Fact]
    public async Task An_unreachable_registry_is_an_outage_not_poison()
    {
        var bytes = await Publisher(OrderSchemas.V1).SerializeAsync(Event("SO-1", 1));
        using var nowhere = new CachedSchemaRegistryClient(new SchemaRegistryConfig { Url = "http://localhost:1", MaxRetries = 1, RequestTimeoutMs = 2_000 });

        var error = Should.Throw<Exception>(() => new OrderReader(nowhere, OrderSchemas.V2).Read(bytes));

        OrderConsumer.IsOutage(error).ShouldBeTrue(error.ToString());
    }

    [Fact]
    public async Task The_standard_deserializer_reads_the_same_bytes_but_in_the_shape_of_the_writer()
    {
        var bytes = await Publisher(OrderSchemas.V1).SerializeAsync(Event("SO-1", 1, 250_000));

        var record = await new AvroDeserializer<GenericRecord>(Lab.Registry).DeserializeAsync(bytes, isNull: false, new SerializationContext(MessageComponentType.Value, Topic));

        record["amount"].ShouldBe(250_000L);
    }

    [Fact]
    public async Task A_producer_cannot_send_with_a_schema_that_was_never_registered() =>
        (await Should.ThrowAsync<SchemaRegistryException>(() => Publisher(OrderSchemas.V2Swap).SerializeAsync(Event("SO-1", 1)))).ErrorCode.ShouldBe(40403);
}
