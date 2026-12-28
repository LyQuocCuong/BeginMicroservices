using System.Text.Json;
using System.Xml.Linq;

namespace ShopFlow.Pipeline;

/// <param name="Folder">With forward slashes and one at the end, from the root of the repository.</param>
/// <param name="References">The folders of the projects it refers to directly.</param>
public sealed record Project(string Name, string Folder, bool IsService, IReadOnlyList<string> References)
{
    /// <summary>ShopFlow.Ordering is deployed as "ordering".</summary>
    public string Service => Name[(Name.LastIndexOf('.') + 1)..].ToLowerInvariant();
}

/// <summary>Which services have to be built again?</summary>
public static class Affected
{
    // What cannot change an image. Whatever is not on this list and belongs to no project (Dockerfile, package versions, the workflow) changes all of them.
    private static readonly string[] Harmless = ["docs/", "tests/", "k8s/", "policy/"];

    public static IReadOnlyList<Project> Projects(string repository) => Directory.GetFiles(Path.Combine(repository, "src"), "*.csproj", SearchOption.AllDirectories).Order().Select(file =>
    {
        var xml = XDocument.Load(file).Root!;
        var folder = Path.GetDirectoryName(file)!;
        var references = xml.Descendants("ProjectReference").Select(r => Relative(repository, Path.GetDirectoryName(Path.GetFullPath(Path.Combine(folder, r.Attribute("Include")!.Value.Replace('\\', '/'))))!));
        return new Project(Path.GetFileNameWithoutExtension(file), Relative(repository, folder), xml.Attribute("Sdk")?.Value == "Microsoft.NET.Sdk.Web", references.ToArray());
    }).ToArray();

    public static IReadOnlyList<string> Services(IReadOnlyList<Project> projects, IEnumerable<string> changedFiles)
    {
        var changed = new HashSet<Project>();
        foreach (var file in changedFiles)
        {
            if (projects.FirstOrDefault(p => file.StartsWith(p.Folder, StringComparison.Ordinal)) is { } owner) changed.Add(owner);
            else if (!file.EndsWith(".md") && !Harmless.Any(file.StartsWith)) return projects.Where(p => p.IsService).Select(p => p.Service).ToArray();
        }

        // Whoever refers to a changed project has changed too, and so on, until nobody is added any more.
        while (projects.Where(p => !changed.Contains(p) && p.References.Any(r => changed.Any(c => c.Folder == r))).ToArray() is { Length: > 0 } more) changed.UnionWith(more);
        return projects.Where(p => p.IsService && changed.Contains(p)).Select(p => p.Service).ToArray();
    }

    /// <summary>
    /// Compares with the commit that each service was last released from, not with the commit before.
    /// A push may have many commits, and the last run may have failed: then its changes are still waiting.
    /// </summary>
    public static IReadOnlyList<string> SinceLastRelease(string repository, string deployed, Action<string> say)
    {
        var projects = Projects(repository);
        return projects.Where(p => p.IsService).Select(p => p.Service).Where(service =>
        {
            var release = Path.Combine(deployed, service + ".json");
            var commit = File.Exists(release) ? JsonDocument.Parse(File.ReadAllText(release)).RootElement.GetProperty("commit").GetString() : null;
            var files = commit is null ? null : Git.ChangedFiles(repository, commit);
            var build = files is null || Services(projects, files).Contains(service);
            say($"{service}: {(commit is null ? "never released" : files is null ? $"{commit} is unknown here" : $"{files.Length} files changed since {commit[..7]}")} -> {(build ? "build" : "nothing to do")}");
            return build;
        }).ToArray();
    }

    private static string Relative(string repository, string folder) => Path.GetRelativePath(repository, folder).Replace('\\', '/') + "/";
}
