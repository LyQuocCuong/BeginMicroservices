using YamlDotNet.Serialization;

namespace ShopFlow.Lab33.Tests;

/// <summary>A place in a YAML document that may be missing. A missing place has no text and no items, and does not throw.</summary>
public sealed class Node(object? value)
{
    public bool Exists => value is not null;
    public string? Text => value as string;
    public IEnumerable<string> Keys => (value as Dictionary<object, object?>)?.Keys.Select(k => (string)k) ?? [];
    public Node this[string key] => new((value as Dictionary<object, object?>)?.GetValueOrDefault(key));
    public Node this[int index] => Items.ElementAtOrDefault(index) ?? new Node(null);
    public IEnumerable<Node> Items => (value as List<object?>)?.Select(v => new Node(v)) ?? [];

    /// <summary>For JSON. YAML knows no types here, so numbers and booleans are recognised by how they look.</summary>
    public object? Plain() => value switch
    {
        Dictionary<object, object?> map => map.ToDictionary(p => (string)p.Key, p => new Node(p.Value).Plain()),
        List<object?> list => list.Select(v => new Node(v).Plain()).ToList(),
        "true" => true,
        "false" => false,
        string text when int.TryParse(text, out var number) => number,
        _ => value,
    };

    public static Node[] Read(string yaml)
    {
        var reader = new DeserializerBuilder().Build();
        return yaml.ReplaceLineEndings("\n").Split("\n---\n").Select(d => new Node(reader.Deserialize<object?>(d))).Where(d => d.Exists).ToArray();
    }
}

public static class Lab
{
    public static string Root { get; } = Find();
    public static string File(string path) => System.IO.File.ReadAllText(Path.Combine(Root, path));

    private static string Find()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
            if (folder.GetFiles("*.slnx").Length > 0) return folder.FullName;
        throw new DirectoryNotFoundException("ShopFlow.Lab33.slnx");
    }
}
