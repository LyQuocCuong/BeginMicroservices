using System.Diagnostics;
using ShopFlow.Pipeline;

namespace ShopFlow.Lab27.Tests;

/// <summary>Build too much and the pipeline is slow. Build too little and a fix never arrives, without any error.</summary>
public sealed class AffectedTests : IDisposable
{
    private static readonly IReadOnlyList<Project> Projects = Affected.Projects(Lab.Root);
    private readonly string _folder = Directory.CreateTempSubdirectory("lab27-").FullName;

    [Theory]
    [InlineData("src/ShopFlow.Ordering/Program.cs", "ordering")]
    [InlineData("src/ShopFlow.Catalog/ShopFlow.Catalog.csproj", "catalog")]
    [InlineData("src/ShopFlow.Pipeline/Affected.cs", "")]
    [InlineData("README.md", "")]
    [InlineData("src/ShopFlow.Ordering/README.md", "ordering")]
    [InlineData("tests/ShopFlow.Lab27.Tests/AffectedTests.cs", "")]
    public void A_change_in_one_place_builds_one_service(string file, string services) => Affected.Services(Projects, [file]).ShouldBe(services.Split(',', StringSplitOptions.RemoveEmptyEntries));

    [Fact]
    public void A_change_in_a_shared_library_builds_everybody_who_uses_it() =>
        Affected.Services(Projects, ["src/ShopFlow.Contracts/Shared.cs"]).ShouldBe(["catalog", "ordering"]);

    [Fact]
    public void Also_when_the_library_is_used_through_another_one()
    {
        Project[] projects = [new("Shop.Web", "src/Web/", true, ["src/Middle/"]), new("Shop.Middle", "src/Middle/", false, ["src/Base/"]), new("Shop.Base", "src/Base/", false, []), new("Shop.Other", "src/Other/", true, [])];
        Affected.Services(projects, ["src/Base/Clock.cs"]).ShouldBe(["web"]);
    }

    [Theory]
    [InlineData("Dockerfile")]
    [InlineData("src/Directory.Packages.props")]
    [InlineData(".github/workflows/release.yaml")]
    [InlineData("something-new.json")]
    public void What_belongs_to_nobody_builds_everything(string file) => Affected.Services(Projects, [file]).ShouldBe(["catalog", "ordering"]);

    [Fact]
    public void A_change_that_was_never_released_is_not_forgotten()
    {
        Directory.CreateDirectory(Path.Combine(_folder, "src/Shop.Ordering"));
        Directory.CreateDirectory(Path.Combine(_folder, "src/Shop.Catalog"));
        foreach (var name in new[] { "Ordering", "Catalog" }) File.WriteAllText(Path.Combine(_folder, $"src/Shop.{name}/Shop.{name}.csproj"), """<Project Sdk="Microsoft.NET.Sdk.Web" />""");
        Git("init", "-q");
        var first = Commit("First");
        File.WriteAllText(Path.Combine(_folder, "src/Shop.Ordering/Program.cs"), "// fixed");
        Commit("Fix ordering");                                   // and the release of this one failed
        File.WriteAllText(Path.Combine(_folder, "README.md"), "A word");
        Commit("Only a note");

        var deployed = Directory.CreateDirectory(Path.Combine(_folder, "deployed")).FullName;
        foreach (var service in new[] { "ordering", "catalog" }) File.WriteAllText(Path.Combine(deployed, service + ".json"), $$"""{"commit":"{{first}}"}""");
        Affected.SinceLastRelease(_folder, deployed, _ => { }).ShouldBe(["ordering"]);
    }

    [Fact]
    public void An_unknown_commit_builds_the_service()
    {
        Directory.CreateDirectory(Path.Combine(_folder, "src/Shop.Ordering"));
        File.WriteAllText(Path.Combine(_folder, "src/Shop.Ordering/Shop.Ordering.csproj"), """<Project Sdk="Microsoft.NET.Sdk.Web" />""");
        Git("init", "-q");
        Commit("First");
        File.WriteAllText(Path.Combine(_folder, "ordering.json"), """{"commit":"0123456789012345678901234567890123456789"}""");
        Affected.SinceLastRelease(_folder, _folder, _ => { }).ShouldBe(["ordering"], "a shallow clone does not know the last release");
    }

    public void Dispose()
    {
        foreach (var file in Directory.GetFiles(_folder, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(_folder, true);
    }

    private string Commit(string message)
    {
        Git("add", "-A");
        Git("-c", "user.name=test", "-c", "user.email=test@shopflow.example", "commit", "-q", "-m", message);
        return Git("rev-parse", "HEAD").Trim();
    }

    private string Git(params string[] arguments)
    {
        using var git = Process.Start(new ProcessStartInfo("git", ["-C", _folder, .. arguments]) { RedirectStandardOutput = true })!;
        var output = git.StandardOutput.ReadToEnd();
        git.WaitForExit();
        git.ExitCode.ShouldBe(0);
        return output;
    }
}
