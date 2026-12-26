using System.Text;
using System.Text.Json.Nodes;
using Confluent.Kafka;
using NJsonSchema;
using RabbitMQ.Client;
using ShopFlow.Tests;

namespace ShopFlow.AppHost.Tests;

/// <summary>The document is only worth something while a test proves that the real bytes match it.</summary>
public sealed class WireContract
{
    private readonly JsonObject _document = ContractFile.Load();

    public IEnumerable<(string Exchange, string RoutingKey)> RabbitAddresses =>
        from channel in (JsonObject)_document["channels"]!
        where channel.Value!["bindings"]!["amqp"] is not null
        select ((string)channel.Value!["bindings"]!["amqp"]!["exchange"]!["name"]!, (string)channel.Value!["address"]!);

    public string LogTopic => (string)_document["channels"]!["orders"]!["address"]!;

    /// <summary>Everything that is wrong with this message according to the document; empty = it matches.</summary>
    public async Task<IReadOnlyList<string>> ProblemsAsync(string json)
    {
        var type = (string?)JsonNode.Parse(json)!["type"];
        var message = ((JsonObject)_document["components"]!["messages"]!).Select(m => m.Value!).SingleOrDefault(m => (string?)m["name"] == type);
        if (message is null) return [$"{type} is not documented"];

        var schema = (JsonObject)message["payload"]!.DeepClone();
        schema["definitions"] = _document["components"]!["schemas"]!.DeepClone();
        // Subscribers ignore unknown fields. The PUBLISHER may not send a field that nobody documented.
        foreach (var (name, definition) in (JsonObject)schema["definitions"]!)
            if (name != "CloudEvent") definition!["additionalProperties"] = false;
        var parsed = await JsonSchema.FromJsonAsync(schema.ToJsonString().Replace("#/components/schemas/", "#/definitions/"));
        return [.. parsed.Validate(json).Select(e => e.ToString())];
    }
}

/// <summary>Listens on RabbitMQ like one more subscriber: a queue of its own, and no publisher knows about it.</summary>
public sealed class Eavesdropper : IAsyncDisposable
{
    private IConnection _connection = null!;
    private IChannel _channel = null!;
    private string _queue = "";

    public static async Task<Eavesdropper> StartAsync(Uri broker, WireContract contract, CancellationToken ct)
    {
        var me = new Eavesdropper { _connection = await new ConnectionFactory { Uri = broker }.CreateConnectionAsync(ct) };
        me._channel = await me._connection.CreateChannelAsync(cancellationToken: ct);
        me._queue = (await me._channel.QueueDeclareAsync(cancellationToken: ct)).QueueName;
        foreach (var (exchange, routingKey) in contract.RabbitAddresses)
            await me._channel.QueueBindAsync(me._queue, exchange, routingKey, cancellationToken: ct);
        return me;
    }

    public async Task<string?> NextAsync(CancellationToken ct) =>
        await _channel.BasicGetAsync(_queue, autoAck: true, ct) is { } message ? Encoding.UTF8.GetString(message.Body.Span) : null;

    public async ValueTask DisposeAsync()
    {
        await _channel.DisposeAsync();
        await _connection.DisposeAsync();
    }
}

/// <summary>Reads the log of all orders from the beginning, without joining a group: nobody else notices.</summary>
public sealed class LogReader : IDisposable
{
    private readonly IConsumer<string, string> _consumer;

    public LogReader(string kafka, string topic)
    {
        _consumer = new ConsumerBuilder<string, string>(new ConsumerConfig { BootstrapServers = kafka, GroupId = "test", EnableAutoCommit = false }).Build();
        using var admin = new DependentAdminClientBuilder(_consumer.Handle).Build();
        _consumer.Assign(admin.GetMetadata(topic, TimeSpan.FromSeconds(10)).Topics[0].Partitions.Select(p => new TopicPartitionOffset(topic, p.PartitionId, Offset.Beginning)));
    }

    public (string Key, string Json)? Next() => _consumer.Consume(TimeSpan.FromMilliseconds(500)) is { } found ? (found.Message.Key, found.Message.Value) : null;

    public void Dispose() => _consumer.Dispose();
}
