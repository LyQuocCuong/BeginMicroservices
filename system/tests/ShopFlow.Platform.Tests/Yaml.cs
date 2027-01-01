using YamlDotNet.Serialization;

namespace ShopFlow.Platform.Tests;

/// <summary>A place in a YAML document that may be missing. A missing place has no text and no items, and does not throw.</summary>
public sealed class Node(object? value)
{
    public bool Exists => value is not null;
    public string? Text => value as string;
    public IEnumerable<string> Keys => (value as Dictionary<object, object?>)?.Keys.Select(k => (string)k) ?? [];
    public Node this[string key] => new((value as Dictionary<object, object?>)?.GetValueOrDefault(key));
    public IEnumerable<Node> Items => (value as List<object?>)?.Select(v => new Node(v)) ?? [];

    public static Node[] Read(string yaml)
    {
        var reader = new DeserializerBuilder().Build();
        return yaml.ReplaceLineEndings("\n").Split("\n---\n").Select(d => new Node(reader.Deserialize<object?>(d))).Where(d => d.Exists).ToArray();
    }
}
