using System.Diagnostics;
using YamlDotNet.Serialization;

namespace ShopFlow.Lab26.Tests;

/// <summary>A place in a YAML document that may be missing. A missing place has no text and no items, and does not throw.</summary>
public sealed class Node(object? value)
{
    public bool Exists => value is not null;
    public string? Text => value as string;
    public Node this[string key] => new((value as Dictionary<object, object?>)?.GetValueOrDefault(key));
    public Node this[int index] => Items.ElementAtOrDefault(index) ?? new Node(null);
    public IEnumerable<Node> Items => (value as List<object?>)?.Select(v => new Node(v)) ?? [];

    public static Node[] Read(string yaml)
    {
        var reader = new DeserializerBuilder().Build();
        return yaml.ReplaceLineEndings("\n").Split("\n---\n").Select(d => new Node(reader.Deserialize<object?>(d))).Where(d => d.Exists).ToArray();
    }

    /// <summary>Every value with its path, so that two documents can be compared line by line.</summary>
    public IEnumerable<string> Lines(string path = "") => value switch
    {
        Dictionary<object, object?> map => map.SelectMany(p => new Node(p.Value).Lines($"{path}/{p.Key}")),
        List<object?> list => list.SelectMany((v, i) => new Node(v).Lines($"{path}/{i}")),
        _ => [$"{path} = {value}"]
    };
}

/// <summary>The folder deploy/, and helm, which must be installed.</summary>
public static class Deploy
{
    public static string Folder { get; } = Find();

    public static string File(string path) => System.IO.File.ReadAllText(Path.Combine(Folder, path));

    /// <summary>All services of all environments, found the way the ApplicationSet finds them.</summary>
    public static IEnumerable<(string Environment, string Service)> Applications => Directory.GetFiles(Path.Combine(Folder, "envs"), "version.yaml", SearchOption.AllDirectories)
        .Select(f => Path.GetRelativePath(Folder, f).Split(Path.DirectorySeparatorChar)).Select(p => (p[1], p[2])).Order();

    public static Node[] Render(string environment, string service) => Node.Read(Helm(environment, service).Output);

    public static (int ExitCode, string Output) Helm(string environment, string service, params string[] more)
    {
        var start = new ProcessStartInfo("helm") { WorkingDirectory = Folder, RedirectStandardOutput = true, RedirectStandardError = true };
        string[] arguments = ["template", service, "charts/service", "-f", $"envs/{environment}/values.yaml", "-f", $"envs/{environment}/{service}/values.yaml",
            "-f", $"envs/{environment}/{service}/version.yaml", "--set", $"name={service}", .. more];
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var helm = Process.Start(start)!;
        var error = helm.StandardError.ReadToEndAsync();
        var output = helm.StandardOutput.ReadToEnd();
        helm.WaitForExit();
        return (helm.ExitCode, helm.ExitCode == 0 ? output : error.Result);
    }

    private static string Find()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
            if (folder.GetFiles("*.slnx").Length > 0) return Path.Combine(folder.FullName, "deploy");
        throw new DirectoryNotFoundException("deploy/");
    }
}
