using System.Text.RegularExpressions;

namespace ShopFlow.Lab27.Tests;

/// <summary>The workflow holds the keys of production. These are the ways in that have been used in real attacks.</summary>
public sealed partial class WorkflowTests
{
    private static readonly string Text = Lab.File(".github/workflows/release.yaml");
    private static readonly Node Workflow = Node.Read(Text).Single();
    private static IEnumerable<(string Job, Node Step)> Steps => Workflow["jobs"].Keys.SelectMany(job => Workflow["jobs"][job]["steps"].Items.Select(step => (job, step)));

    [Fact]
    public void Every_action_is_pinned_to_a_commit()
    {
        foreach (var (_, step) in Steps.Where(s => s.Step["uses"].Exists)) step["uses"].Text!.ShouldMatch("@[0-9a-f]{40}$", "a tag can be moved to other code");
    }

    [Fact]
    public void Every_tool_image_is_pinned_to_a_digest()
    {
        foreach (var (_, step) in Steps.Where(s => s.Step["run"].Text?.Contains("docker run") == true)) step["run"].Text!.ShouldContain("@sha256:");
    }

    [Fact]
    public void Nothing_is_allowed_unless_a_job_asks_for_it()
    {
        Workflow["permissions"].Exists.ShouldBeTrue();
        Workflow["permissions"].Text.ShouldNotBe("write-all");
        Workflow["permissions"].Keys.ShouldBeEmpty();
        foreach (var job in Workflow["jobs"].Keys) Workflow["jobs"][job]["permissions"]["contents"].Text.ShouldBe("read", job);
    }

    [Fact]
    public void Text_from_outside_never_becomes_part_of_a_script()
    {
        foreach (var (job, step) in Steps.Where(s => s.Step["run"].Exists)) Expression().IsMatch(step["run"].Text!).ShouldBeFalse($"{job}: pass it as an environment variable: {step["run"].Text}");
    }

    [Fact]
    public void Strangers_cannot_start_it() => Workflow["on"].Keys.ShouldBe(["push"]);

    [Fact]
    public void It_sees_the_whole_history() =>
        Workflow["jobs"]["affected"]["steps"].Items.First()["with"]["fetch-depth"].Text.ShouldBe("0", "the last release may be many commits back");

    [Fact]
    public void It_signs_the_digest_and_not_the_tag()
    {
        var lines = Steps.Where(s => s.Step["run"].Exists).SelectMany(s => s.Step["run"].Text!.Split('\n')).Where(l => l.TrimStart().StartsWith("cosign sign ") || l.TrimStart().StartsWith("cosign attest ")).ToArray();
        lines.Length.ShouldBe(3, "one signature, the list of contents and the provenance");
        foreach (var line in lines) line.ShouldContain("@$DIGEST");
    }

    [GeneratedRegex(@"\$\{\{")]
    private static partial Regex Expression();
}
