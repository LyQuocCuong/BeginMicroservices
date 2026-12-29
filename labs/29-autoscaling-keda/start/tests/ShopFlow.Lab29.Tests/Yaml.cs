using YamlDotNet.Serialization;

namespace ShopFlow.Lab29.Tests;

/// <summary>A place in a YAML document that may be missing. A missing place has no text and no items, and does not throw.</summary>
public sealed class Node(object? value)
{
    public bool Exists => value is not null;
    public string? Text => value as string;
    public IEnumerable<string> Keys => (value as Dictionary<object, object?>)?.Keys.Select(k => (string)k) ?? [];
    public Node this[string key] => new((value as Dictionary<object, object?>)?.GetValueOrDefault(key));
    public Node this[int index] => Items.ElementAtOrDefault(index) ?? new Node(null);
    public IEnumerable<Node> Items => (value as List<object?>)?.Select(v => new Node(v)) ?? [];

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
        throw new DirectoryNotFoundException("ShopFlow.Lab29.slnx");
    }
}
