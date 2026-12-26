using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using NJsonSchema;
using RabbitMQ.Client;
using YamlDotNet.RepresentationModel;

namespace ShopFlow.AppHost.Tests;

/// <summary>The document is only worth something while a test proves that the real bytes match it.</summary>
public sealed class WireContract
{
    private readonly JsonObject _document;

    public WireContract()
    {
        var yaml = new YamlStream();
        using var reader = File.OpenText(Path.Combine(AppContext.BaseDirectory, "shopflow.asyncapi.yaml"));
        yaml.Load(reader);
        _document = (JsonObject)ToJson(yaml.Documents[0].RootNode)!;
    }

    public IEnumerable<(string Exchange, string RoutingKey)> Addresses =>
        ((JsonObject)_document["channels"]!).Select(c => ((string)c.Value!["bindings"]!["amqp"]!["exchange"]!["name"]!, (string)c.Value!["address"]!));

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

    private static JsonNode? ToJson(YamlNode node) => node switch
    {
        YamlMappingNode map => new JsonObject(map.Children.Select(c => KeyValuePair.Create(((YamlScalarNode)c.Key).Value!, ToJson(c.Value)))),
        YamlSequenceNode list => new JsonArray([.. list.Children.Select(ToJson)]),
        YamlScalarNode { Style: not YamlDotNet.Core.ScalarStyle.Plain } text => text.Value,
        YamlScalarNode { Value: "true" or "false" } flag => flag.Value == "true",
        YamlScalarNode number when decimal.TryParse(number.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var value) => value,
        YamlScalarNode plain => plain.Value,
        _ => throw new NotSupportedException(node.GetType().Name),
    };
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
        foreach (var (exchange, routingKey) in contract.Addresses)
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
