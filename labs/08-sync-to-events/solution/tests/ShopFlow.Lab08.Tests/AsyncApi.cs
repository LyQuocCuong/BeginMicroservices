using System.Globalization;
using System.Text.Json.Nodes;
using NJsonSchema;
using YamlDotNet.RepresentationModel;

namespace ShopFlow.Lab08.Tests;

/// <summary>Reads contracts/ordering.asyncapi.yaml and turns the payload of a message into a JSON Schema.</summary>
public sealed class AsyncApi
{
    private readonly JsonObject _document;

    private AsyncApi(JsonObject document) => _document = document;

    public static AsyncApi Load()
    {
        var yaml = new YamlStream();
        using var reader = File.OpenText(Path.Combine(AppContext.BaseDirectory, "ordering.asyncapi.yaml"));
        yaml.Load(reader);
        return new AsyncApi((JsonObject)ToJson(yaml.Documents[0].RootNode)!);
    }

    public string Version => (string)_document["asyncapi"]!;
    public string DefaultContentType => (string)_document["defaultContentType"]!;
    public JsonObject Channels => (JsonObject)_document["channels"]!;
    public JsonObject Message(string name) => (JsonObject)_document["components"]!["messages"]![name]!;
    public JsonObject Example(string message) => (JsonObject)Message(message)["examples"]![0]!["payload"]!;

    public (string Exchange, string RoutingKey) AddressOf(string channel) =>
        ((string)Channels[channel]!["bindings"]!["amqp"]!["exchange"]!["name"]!, (string)Channels[channel]!["address"]!);

    /// <summary>Everything that is wrong with this message according to the document; empty = it matches.</summary>
    public async Task<IReadOnlyList<string>> ProblemsAsync(string message, string json)
    {
        var schema = (JsonObject)Message(message)["payload"]!.DeepClone();
        schema["definitions"] = _document["components"]!["schemas"]!.DeepClone();
        // Subscribers ignore unknown fields. The PUBLISHER may not send a field that nobody documented.
        foreach (var (name, definition) in (JsonObject)schema["definitions"]!)
            if (name != "CloudEvent") definition!["additionalProperties"] = false;
        var parsed = await JsonSchema.FromJsonAsync(schema.ToJsonString().Replace("#/components/schemas/", "#/definitions/"));
        return [.. parsed.Validate(json).Select(e => $"{e.Path}: {e.Kind} {string.Join("; ", (e as NJsonSchema.Validation.ChildSchemaValidationError)?.Errors.Values.SelectMany(x => x).Select(x => $"{x.Path}: {x.Kind}") ?? [])}")];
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
