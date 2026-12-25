using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Confluent.Kafka;
using Google.Protobuf;
using ProtoTime = Google.Protobuf.WellKnownTypes.Timestamp;
using ShopFlow.Streaming;

namespace ShopFlow.Drill;

/// <summary>The same 20,000 events in three formats: bytes per event, and bytes on the disk of the broker.</summary>
public sealed class SizeDrill(Lab lab)
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    public Task RunAsync() => lab.UsingTopicAsync("drill-size", async (topic, _) =>
    {
        var events = SampleOrders.Create(6_667, abroad: 10).Take(20_000).ToArray();
        await lab.RegisterAsync(topic, OrderSchemas.Text("order-event.v2.avsc"));
        using var publisher = lab.Publisher(topic, OrderSchemas.V2);
        var avro = new List<byte[]>();
        foreach (var e in events) avro.Add(await publisher.SerializeAsync(e));          // 5 bytes in front: 0 and the schema id

        // JSON Schema: the same 5 bytes in front. Protobuf: 6, because one more byte says which message of the .proto file it is.
        await PrintAsync("JSON, no registry", [.. events.Select(e => JsonSerializer.SerializeToUtf8Bytes(e, Web))]);
        await PrintAsync("JSON Schema", [.. events.Select(e => (byte[])[0, 0, 0, 0, 1, .. JsonSerializer.SerializeToUtf8Bytes(e, Web)])]);
        await PrintAsync("Protobuf", [.. events.Select(e => (byte[])[0, 0, 0, 0, 1, 0, .. ToProto(e).ToByteArray()])]);
        await PrintAsync("Avro", avro);
        Console.WriteLine($"one event as JSON: {JsonSerializer.Serialize(events[0], Web)}");

        async Task PrintAsync(string format, IReadOnlyList<byte[]> values)
        {
            var disk = new Dictionary<CompressionType, double>();
            foreach (var compression in new[] { CompressionType.None, CompressionType.Lz4 })
            {
                var sizeTopic = $"{topic}-{format.Replace(", ", "-").Replace(' ', '-')}-{compression}".ToLowerInvariant();
                await OrdersTopic.CreateAsync(lab.Admin, sizeTopic, partitions: 1);
                try
                {
                    var config = new ProducerConfig { BootstrapServers = lab.Servers, Acks = Acks.All, CompressionType = compression, LingerMs = 100 };
                    using (var producer = new ProducerBuilder<string, byte[]>(config).Build())
                    {
                        for (var i = 0; i < events.Length; i++) producer.Produce(sizeTopic, new Message<string, byte[]> { Key = events[i].OrderId, Value = values[i] });
                        producer.Flush();
                    }
                    disk[compression] = await DiskAsync(sizeTopic) / (double)events.Length;
                }
                finally { await lab.Admin.DeleteTopicsAsync([sizeTopic]); }
            }
            Console.WriteLine($"{format,-18} {values.Average(v => v.Length),6:F1} bytes per value   on disk with key: {disk[CompressionType.None],6:F1}   with lz4: {disk[CompressionType.Lz4],6:F1}");
        }
    });

    private static async Task<long> DiskAsync(string topic)
    {
        using var docker = Process.Start(new ProcessStartInfo("docker",
            ["exec", "sf10-kafka", "/opt/kafka/bin/kafka-log-dirs.sh", "--bootstrap-server", "localhost:19092", "--describe", "--topic-list", topic]) { RedirectStandardOutput = true })!;
        var output = await docker.StandardOutput.ReadToEndAsync();
        await docker.WaitForExitAsync();
        var json = JsonNode.Parse(output[output.IndexOf('{')..])!;
        return (long)json["brokers"]![0]!["logDirs"]![0]!["partitions"]![0]!["size"]!;
    }

    private static Proto.OrderEvent ToProto(OrderEvent e) => new()
    {
        EventId = e.EventId.ToString(), OrderId = e.OrderId, Sequence = e.Sequence, Type = (Proto.OrderEventType)(int)e.Type, Country = e.Country,
        OccurredAt = ProtoTime.FromDateTimeOffset(DateTimeOffset.FromUnixTimeMilliseconds(e.OccurredAt.ToUnixTimeMilliseconds())),
        Total = new Proto.Money { Value = e.Amount.Value, Currency = e.Amount.Currency },
    };
}
