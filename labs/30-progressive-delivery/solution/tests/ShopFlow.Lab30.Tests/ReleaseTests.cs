namespace ShopFlow.Lab30.Tests;

/// <summary>Reads k8s/ and checks how a release is done.</summary>
public sealed class ReleaseTests
{
    private static Node[] All { get; } = Directory.GetFiles(Path.Combine(Lab.Root, "k8s"), "*.yaml").Where(f => !f.EndsWith("argo-rollouts.yaml")).SelectMany(f => Node.Read(File.ReadAllText(f))).ToArray();
    private static Node Rollout => All.FirstOrDefault(d => d["kind"].Text == "Rollout") ?? new Node(null);
    private static Node Canary => Rollout["spec"]["strategy"]["canary"];
    private static Node Template => All.FirstOrDefault(d => d["kind"].Text == "AnalysisTemplate") ?? new Node(null);
    private static Node Flag => Node.Read(Lab.File("k8s/flags.yaml"))[0]["spec"]["flagSpec"]["flags"]["new-card-check"];

    [Fact]
    public void A_release_starts_small_and_grows_in_steps()
    {
        var weights = Canary["steps"].Items.Where(s => s["setWeight"].Exists).Select(s => int.Parse(s["setWeight"].Text!)).ToArray();
        weights.Length.ShouldBeGreaterThanOrEqualTo(2);
        weights[0].ShouldBeLessThanOrEqualTo(10, "a mistake should reach few customers");
        weights.ShouldBe(weights.Order());
        All.ShouldNotContain(d => d["kind"].Text == "Deployment" && d["metadata"]["name"].Text == "checkout");
    }

    [Fact]
    public void After_every_step_somebody_looks()
    {
        var steps = Canary["steps"].Items.ToArray();
        steps.ShouldNotBeEmpty();
        for (var i = 0; i < steps.Length; i++)
            if (steps[i]["setWeight"].Exists) steps.ElementAtOrDefault(i + 1)?["analysis"].Exists.ShouldBeTrue($"step {i + 1} changes the weight, and nobody checks it");
        foreach (var analysis in steps.Where(s => s["analysis"].Exists).Select(s => s["analysis"]))
        {
            analysis["templates"][0]["templateName"].Text.ShouldBe(Template["metadata"]["name"].Text);
            analysis["args"].Items.Select(a => a["valueFrom"]["podTemplateHashValue"].Text).ShouldBe(["Latest", "Stable"], ignoreOrder: true);
        }
    }

    [Fact]
    public void The_gateway_splits_the_customers_and_an_apply_does_not_disturb_it()
    {
        var plugin = Canary["trafficRouting"]["plugins"]["argoproj-labs/gatewayAPI"];
        var route = All.Single(d => d["kind"].Text == "HTTPRoute");
        plugin["httpRoute"].Text.ShouldBe(route["metadata"]["name"].Text);
        var weights = route["spec"]["rules"][0]["backendRefs"].Items.ToDictionary(b => b["name"].Text!, b => b["weight"].Text);
        weights.ShouldContainKeyAndValue(Canary["stableService"].Text!, "100");
        weights.ShouldContainKeyAndValue(Canary["canaryService"].Text!, "0");
        var services = All.Where(d => d["kind"].Text == "Service").Select(d => d["metadata"]["name"].Text);
        weights.Keys.ShouldBeSubsetOf(services);
    }

    [Fact]
    public void The_flag_is_off_by_default_and_somebody_has_to_remove_it()
    {
        Flag["variants"][Flag["defaultVariant"].Text!].Text.ShouldBe("false");
        Flag["targeting"]["fractional"][0][0].Text.ShouldBe("on", "with \"on\" first, more percent never takes the feature away from anybody");
        Flag["targeting"]["fractional"].Items.Sum(b => int.Parse(b[1].Text!)).ShouldBe(100);
        Flag["metadata"]["owner"].Text.ShouldNotBeNullOrEmpty();
        DateOnly.TryParse(Flag["metadata"]["remove_by"].Text, out _).ShouldBeTrue("a flag without an end stays forever");
    }
}
