using System.Text.Json;

namespace ShopFlow.Coupling;

/// <summary>A proposed split: which service would own which files. A candidate architecture you can argue about.</summary>
public sealed class ServiceMap(string name, IReadOnlyDictionary<string, string[]> services)
{
    private readonly int _autoDepth;

    public string Name { get; } = name;
    public IReadOnlyDictionary<string, string[]> Services { get; } = services;

    private ServiceMap(int autoDepth) : this($"auto, {autoDepth} folder level(s)", new Dictionary<string, string[]>()) =>
        _autoDepth = autoDepth;

    /// <summary>"path/to/map.json", or "auto:2" = the first two folders of a path are the "service".</summary>
    public static ServiceMap Load(string pathOrAuto)
    {
        if (pathOrAuto.StartsWith("auto:")) return new ServiceMap(int.Parse(pathOrAuto["auto:".Length..]));
        var file = JsonSerializer.Deserialize<MapFile>(File.ReadAllText(pathOrAuto), JsonSerializerOptions.Web)!;
        return new ServiceMap(file.Name, file.Services);
    }

    /// <summary>The service that owns a file, or null when nobody does (docs, build files…). The LONGEST prefix wins.</summary>
    public string? ServiceOf(string file)
    {
        if (_autoDepth > 0)
        {
            var folders = file.Split('/')[..^1];
            return folders.Length == 0 ? null : string.Join('/', folders.Take(_autoDepth));
        }

        // TODO Lab 01 (1): find the service whose prefix matches the file. When several match, the LONGEST prefix wins
        // ("src/Product/ProductPrice" beats "src/Product/"). No match → null.
        throw new NotImplementedException("TODO Lab 01 (1)");
    }

    private sealed record MapFile(string Name, Dictionary<string, string[]> Services);
}
