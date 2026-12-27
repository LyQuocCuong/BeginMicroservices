using YamlDotNet.Serialization;

namespace ShopFlow.Lab25.Tests;

/// <summary>Reads k8s/ordering.yaml. These rules need no cluster; "lab.ps1 rollout" and "lab.ps1 drain" show that they are enough.</summary>
public sealed class ManifestTests
{
    private static readonly Node[] Documents = Read();
    private static Node Deployment => Kind("Deployment");
    private static Node Pod => Deployment["spec"]["template"]["spec"];
    private static Node Container => Pod["containers"][0];

    [Fact]
    public void Customers_come_only_when_the_pod_is_ready() =>
        Container["readinessProbe"]["httpGet"]["path"].Text.ShouldBe("/health/ready");

    [Fact]
    public void A_pod_is_restarted_only_when_it_is_stuck()
    {
        var probe = Container["livenessProbe"];
        probe["httpGet"]["path"].Text.ShouldBe("/health/live");
        (probe["periodSeconds"].Number(10) * probe["failureThreshold"].Number(3)).ShouldBeGreaterThanOrEqualTo(20, "one slow garbage collection must not cost a restart");
    }

    [Fact]
    public void The_pod_keeps_serving_until_everybody_knows_that_it_leaves()
    {
        // No "exec": the image has no shell.
        Container["lifecycle"]["preStop"]["sleep"]["seconds"].Number(0).ShouldBeGreaterThanOrEqualTo(5);
    }

    [Fact]
    public void There_is_time_to_finish_before_the_kernel_kills()
    {
        var app = Container["env"].Items.Where(e => e["name"].Text == "SHUTDOWNSECONDS").Select(e => e["value"].Number(0)).FirstOrDefault();
        app.ShouldBeGreaterThanOrEqualTo(3, "an order takes up to 1.5 seconds");
        var needed = Container["lifecycle"]["preStop"]["sleep"]["seconds"].Number(0) + app;
        Pod["terminationGracePeriodSeconds"].Number(30).ShouldBeGreaterThan(needed);
    }

    [Fact]
    public void A_release_never_takes_a_pod_away_before_the_new_one_has_proved_itself()
    {
        Deployment["spec"]["strategy"]["rollingUpdate"]["maxUnavailable"].Text.ShouldBe("0");
        var preStop = Container["lifecycle"]["preStop"]["sleep"]["seconds"].Number(0);
        Deployment["spec"]["minReadySeconds"].Number(0).ShouldBeGreaterThanOrEqualTo(Math.Max(3, preStop), "a container that is being killed runs on during preStop and may look ready");
    }

    [Fact]
    public void The_pod_has_the_memory_that_it_needs()
    {
        const int priceList = 60;
        var limit = Container["resources"]["limits"]["memory"].Megabytes;
        var request = Container["resources"]["requests"]["memory"].Megabytes;
        limit.ShouldBeGreaterThanOrEqualTo(2 * priceList);
        request.ShouldBeInRange(priceList, limit);
    }

    [Fact]
    public void Maintenance_takes_one_pod_at_a_time()
    {
        var replicas = Deployment["spec"]["replicas"].Number(1);
        var budget = Kind("PodDisruptionBudget")["spec"];
        budget["selector"]["matchLabels"]["app"].Text.ShouldBe("ordering");
        var mayLeave = budget["maxUnavailable"].Exists ? budget["maxUnavailable"].Number(0) : replicas - budget["minAvailable"].Number(0);
        mayLeave.ShouldBe(1, "0 blocks the maintenance of the node for ever, 2 is too many");
    }

    [Fact]
    public void The_pods_do_not_share_one_node() =>
        Pod["topologySpreadConstraints"].Items.ShouldContain(c => c["topologyKey"].Text == "kubernetes.io/hostname");

    [Fact]
    public void The_namespace_refuses_pods_with_too_many_rights()
    {
        Kind("Namespace")["metadata"]["labels"]["pod-security.kubernetes.io/enforce"].Text.ShouldBe("restricted");
        Pod["securityContext"]["runAsNonRoot"].Text.ShouldBe("true");
        Container["securityContext"]["readOnlyRootFilesystem"].Text.ShouldBe("true");
    }

    [Fact]
    public void The_gateway_repeats_only_what_never_reached_the_app()
    {
        var retry = Kind("BackendTrafficPolicy")["spec"]["retry"]["retryOn"];
        retry["triggers"].Items.Select(t => t.Text).ShouldBe(["connect-failure"]);
        retry["httpStatusCodes"].Exists.ShouldBeFalse("the order may have been taken although the answer was an error");
    }

    private static Node Kind(string kind) => Documents.FirstOrDefault(d => d["kind"].Text == kind) ?? new Node(null);

    private static Node[] Read()
    {
        var yaml = new DeserializerBuilder().Build();
        return File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ordering.yaml")).ReplaceLineEndings("\n")
            .Split("\n---\n").Select(d => new Node(yaml.Deserialize<object?>(d))).ToArray();
    }

    /// <summary>A place in the YAML that may be missing. A missing place has no text and no items, and does not throw.</summary>
    private sealed class Node(object? value)
    {
        public bool Exists => value is not null;
        public string? Text => value as string;
        public Node this[string key] => new((value as Dictionary<object, object?>)?.GetValueOrDefault(key));
        public Node this[int index] => Items.ElementAtOrDefault(index) ?? new Node(null);
        public IEnumerable<Node> Items => (value as List<object?>)?.Select(v => new Node(v)) ?? [];
        public int Number(int whenMissing) => Text is null ? whenMissing : int.Parse(Text);
        public int Megabytes => Text is null ? 0 : Text.EndsWith("Gi") ? int.Parse(Text[..^2]) * 1024 : int.Parse(Text.Replace("Mi", ""));
    }
}
