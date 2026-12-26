using System.Globalization;
using System.Text.Json.Nodes;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace ShopFlow.Tests;

/// <summary>contracts/shopflow.asyncapi.yaml as JSON.</summary>
public static class ContractFile
{
    public const string Current = "shopflow.asyncapi.yaml";

    public static JsonObject Load(string file = Current) => Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, file)));

    public static JsonObject Parse(string text)
    {
        var yaml = new YamlStream();
        yaml.Load(new StringReader(text));
        return (JsonObject)ToJson(yaml.Documents[0].RootNode)!;
    }

    private static JsonNode? ToJson(YamlNode node) => node switch
    {
        YamlMappingNode map => new JsonObject(map.Children.Select(c => KeyValuePair.Create(((YamlScalarNode)c.Key).Value!, ToJson(c.Value)))),
        YamlSequenceNode list => new JsonArray([.. list.Children.Select(ToJson)]),
        YamlScalarNode { Style: not ScalarStyle.Plain } text => text.Value,
        YamlScalarNode { Value: "true" or "false" } flag => flag.Value == "true",
        YamlScalarNode number when decimal.TryParse(number.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var value) => value,
        YamlScalarNode plain => plain.Value,
        _ => throw new NotSupportedException(node.GetType().Name),
    };
}
