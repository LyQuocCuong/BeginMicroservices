namespace ShopFlow.Lab27.Tests;

/// <summary>Reads the policy. Whether the cluster obeys it is shown by ".\lab.ps1 forge ...".</summary>
public sealed class PolicyTests
{
    private static readonly Node Policy = Node.Read(Lab.File("policy/images.yaml")).Single()["spec"];
    private static readonly string[] Rules = Policy["validations"].Items.Select(v => v["expression"].Text!).ToArray();

    [Fact]
    public void It_refuses_and_does_not_only_write_it_down() => Policy["validationActions"].Items.Select(a => a.Text).ShouldBe(["Deny"]);

    [Fact]
    public void It_looks_at_every_image_and_not_only_at_ours() => Policy["matchImageReferences"][0]["glob"].Text.ShouldBe("*");

    [Fact]
    public void It_looks_at_every_kind_of_container()
    {
        var images = Policy["variables"].Items.FirstOrDefault(v => v["name"].Text == "images")?["expression"].Text ?? "";
        foreach (var kind in new[] { "images.containers", "images.initContainers", "images.ephemeralContainers" }) images.ShouldContain(kind);
        foreach (var rule in Rules) rule.ShouldStartWith("variables.images.all(");
        Policy["matchConstraints"]["resourceRules"][0]["resources"].Items.Select(r => r.Text).ShouldContain("pods/ephemeralcontainers", "kubectl debug");
    }

    [Fact]
    public void It_asks_for_a_signature_and_for_the_main_branch()
    {
        Rules.ShouldContain(r => r.Contains("verifyImageSignatures"));
        Rules.ShouldContain(r => r.Contains("verifyAttestationSignatures") && r.Contains("workflow.ref == \"refs/heads/main\""));
    }
}
