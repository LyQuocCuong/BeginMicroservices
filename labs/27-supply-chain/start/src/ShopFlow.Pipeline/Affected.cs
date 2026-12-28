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
    public static IReadOnlyList<Project> Projects(string repository) => Directory.GetFiles(Path.Combine(repository, "src"), "*.csproj", SearchOption.AllDirectories).Order().Select(file =>
    {
        var xml = XDocument.Load(file).Root!;
        var folder = Path.GetDirectoryName(file)!;
        var references = xml.Descendants("ProjectReference").Select(r => Relative(repository, Path.GetDirectoryName(Path.GetFullPath(Path.Combine(folder, r.Attribute("Include")!.Value.Replace('\\', '/'))))!));
        return new Project(Path.GetFileNameWithoutExtension(file), Relative(repository, folder), xml.Attribute("Sdk")?.Value == "Microsoft.NET.Sdk.Web", references.ToArray());
    }).ToArray();

    // TODO Lab 27 (1a): ShopFlow.Contracts is no service, but it is inside of two of them. And what about the Dockerfile?
    public static IReadOnlyList<string> Services(IReadOnlyList<Project> projects, IEnumerable<string> changedFiles) =>
        projects.Where(p => p.IsService && changedFiles.Any(f => f.StartsWith(p.Folder, StringComparison.Ordinal))).Select(p => p.Service).ToArray();

    // TODO Lab 27 (1b): the last run has failed, and the push after it only touched a README. When will the fix be released?
    public static IReadOnlyList<string> SinceLastRelease(string repository, string deployed, Action<string> say)
    {
        var projects = Projects(repository);
        return projects.Where(p => p.IsService).Select(p => p.Service).Where(service =>
        {
            var release = Path.Combine(deployed, service + ".json");
            var commit = File.Exists(release) ? JsonDocument.Parse(File.ReadAllText(release)).RootElement.GetProperty("commit").GetString() : null;
            var files = commit is null ? null : Git.ChangedFiles(repository, "HEAD~1");
            var build = files is null || Services(projects, files).Contains(service);
            say($"{service}: {(commit is null ? "never released" : files is null ? $"{commit} is unknown here" : $"{files.Length} files changed since {commit[..7]}")} -> {(build ? "build" : "nothing to do")}");
            return build;
        }).ToArray();
    }

    private static string Relative(string repository, string folder) => Path.GetRelativePath(repository, folder).Replace('\\', '/') + "/";
}
