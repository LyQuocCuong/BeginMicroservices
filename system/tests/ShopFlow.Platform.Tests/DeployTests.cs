using System.Diagnostics;
using Npgsql;
using ShopFlow.ServiceDefaults;

namespace ShopFlow.Platform.Tests;

/// <summary>What Kubernetes is told to run (Labs 24, 25, 28, 29). Needs helm, but no cluster and no Docker.</summary>
public sealed class DeployTests
{
    private static readonly string System = FindSystem();
    private static readonly Lazy<Node[]> Chart = new(Render);

    private static IEnumerable<Node> All(string kind) => Chart.Value.Where(d => d["kind"].Text == kind);
    private static Node One(string kind, string name) => All(kind).Single(d => d["metadata"]["name"].Text == name);
    private static Node Pod(string service) => One("Deployment", service)["spec"]["template"]["spec"];
    private static Node Container(string service) => Pod(service)["containers"].Items.Single();
    private static string? Setting(string service, string name) => Container(service)["env"].Items.SingleOrDefault(e => e["name"].Text == name)?["value"].Text;
    private static int Number(Node node) => int.Parse(node.Text!);

    [Fact]
    public void Every_service_of_the_system_is_deployed_and_nothing_else() =>
        All("Deployment").Select(d => d["metadata"]["name"].Text).ShouldBe(ServiceHosts.All.Select(row => row.Data), ignoreOrder: true);

    [Theory, MemberData(nameof(ServiceHosts.All), MemberType = typeof(ServiceHosts))]
    public void A_pod_has_no_rights_it_does_not_need(string service)
    {
        Pod(service)["securityContext"]["runAsNonRoot"].Text.ShouldBe("true");
        Pod(service)["automountServiceAccountToken"].Text.ShouldBe("false");
        Pod(service)["serviceAccountName"].Text.ShouldBe(service, "one identity for each, not one for all");
        var container = Container(service)["securityContext"];
        container["readOnlyRootFilesystem"].Text.ShouldBe("true");
        container["allowPrivilegeEscalation"].Text.ShouldBe("false");
        container["capabilities"]["drop"].Items.Single().Text.ShouldBe("ALL");
    }

    [Theory, MemberData(nameof(ServiceHosts.All), MemberType = typeof(ServiceHosts))]
    public void A_release_or_a_lost_node_never_takes_the_last_pod(string service)
    {
        var spec = One("Deployment", service)["spec"];
        Number(spec["replicas"]).ShouldBeGreaterThanOrEqualTo(2);
        spec["strategy"]["rollingUpdate"]["maxUnavailable"].Text.ShouldBe("0");
        One("PodDisruptionBudget", service)["spec"]["maxUnavailable"].Text.ShouldBe("1");

        // Leaving: wait until nobody sends anything any more, then the service finishes its work, and only then the kernel may kill it.
        var preStop = Number(Container(service)["lifecycle"]["preStop"]["sleep"]["seconds"]);
        Number(spec["minReadySeconds"]).ShouldBeGreaterThanOrEqualTo(preStop);
        using var host = ServiceHosts.Start(service);
        var shutdown = ((Microsoft.Extensions.Options.IOptions<Microsoft.Extensions.Hosting.HostOptions>)host.Services.GetService(
            typeof(Microsoft.Extensions.Options.IOptions<Microsoft.Extensions.Hosting.HostOptions>))!).Value.ShutdownTimeout.TotalSeconds;
        Number(Pod(service)["terminationGracePeriodSeconds"]).ShouldBeGreaterThan(preStop + (int)shutdown);
    }

    [Theory, MemberData(nameof(ServiceHosts.All), MemberType = typeof(ServiceHosts))]
    public void Kubernetes_asks_the_two_questions_of_our_standard(string service)
    {
        Container(service)["readinessProbe"]["httpGet"]["path"].Text.ShouldBe(ServiceDefaultsExtensions.ReadyPath);
        Container(service)["livenessProbe"]["httpGet"]["path"].Text.ShouldBe(ServiceDefaultsExtensions.LivePath);
        Container(service)["resources"]["limits"].Keys.ShouldBe(["memory"]);
    }

    [Fact]
    public void All_pools_of_all_pods_fit_on_the_server_even_while_everything_is_released_at_once()
    {
        var connections = 0;
        foreach (var service in All("Deployment").Select(d => d["metadata"]["name"].Text!))
        {
            if (Setting(service, "ConnectionStrings__database") is not { } address) continue;
            var pool = new NpgsqlConnectionStringBuilder(address).MaxPoolSize;
            using var host = ServiceHosts.Start(service);
            var pools = host.Services.GetService(typeof(Messaging.Outbox)) is null ? 1 : 2;      // its own, and the one of Wolverine
            var spec = One("Deployment", service)["spec"];
            connections += (Number(spec["replicas"]) + Number(spec["strategy"]["rollingUpdate"]["maxSurge"])) * pools * pool;
        }

        var limit = Postgres("postgres")["args"].Items.Select(a => a.Text!).Single(a => a.StartsWith("max_connections="));
        connections.ShouldBeInRange(1, int.Parse(limit["max_connections=".Length..]) - 10, "ten stay free for administrators and shop.ps1");
    }

    /// <summary>
    /// "Two" has to mean two nodes. A drain once left both on one, Kubernetes never moved them apart again, and when that node died the whole shop was
    /// gone for as long as we watched (Lab 32). With a hard rule a third one has no place, so a new version must take the place of an old one.
    /// </summary>
    [Fact]
    public void The_two_doors_of_the_shop_are_never_on_one_node()
    {
        var envoy = Node.Read(File.ReadAllText(Path.Combine(System, "deploy", "gateway.yaml"))).Single(n => n["kind"].Text == "EnvoyProxy")
            ["spec"]["provider"]["kubernetes"]["envoyDeployment"];
        envoy["replicas"].Text.ShouldBe("2");
        envoy["pod"]["topologySpreadConstraints"].Items.Single()["whenUnsatisfiable"].Text.ShouldBe("DoNotSchedule");
        envoy["strategy"]["rollingUpdate"]["maxSurge"].Text.ShouldBe("0");
    }

    /// <summary>A copy without the log goes back to last night only, and the log without a copy goes nowhere (Lab 33).</summary>
    [Fact]
    public void The_databases_have_a_way_back_in_time()
    {
        var settings = Postgres("postgres")["args"].Items.Select(a => a.Text!).ToArray();
        settings.ShouldContain("archive_mode=on");
        settings.ShouldContain("archive_command=/scripts/backup.sh archive %p %f");
        int.Parse(settings.Single(a => a.StartsWith("archive_timeout="))["archive_timeout=".Length..]).ShouldBeInRange(1, 300);

        Postgres("backup")["command"].Items.Select(c => c.Text).ShouldBe(["/scripts/backup.sh", "nightly"]);
        Claim("postgres", "backup").ShouldNotBe(Claim("postgres", "data"), "not in the same volume as what it protects");
    }

    /// <summary>The restored one must never write into the archive that it was made from.</summary>
    [Fact]
    public void A_restored_database_can_read_the_archive_and_not_write_it()
    {
        var pod = Node.Read(File.ReadAllText(Path.Combine(System, "deploy", "restored.yaml"))).Single()["spec"];
        pod["containers"].Items.Single()["args"].Items.Single().Text!.ShouldContain("archive_mode=off");
        foreach (var container in pod["containers"].Items.Concat(pod["initContainers"].Items))
            container["volumeMounts"].Items.Single(m => m["name"].Text == "backup")["readOnly"].Text.ShouldBe("true");
    }

    [Theory, MemberData(nameof(ServiceHosts.All), MemberType = typeof(ServiceHosts))]
    public void Secrets_come_from_the_Secret_of_the_service_and_never_from_the_chart(string service)
    {
        Container(service)["envFrom"].Items.Select(e => e["secretRef"]["name"].Text).ShouldBe([service]);
        foreach (var setting in Container(service)["env"].Items)
        {
            (setting["valueFrom"]["secretKeyRef"]["name"].Text ?? service).ShouldBe(service);
            (setting["value"].Text ?? "").Replace("Password=$(DATABASE_PASSWORD)", "").ShouldNotContain("password", Case.Insensitive);
        }
    }

    [Theory, MemberData(nameof(ServiceHosts.All), MemberType = typeof(ServiceHosts))]
    public void Two_pods_of_a_service_report_as_two(string service)
    {
        Setting(service, "OTEL_SERVICE_NAME").ShouldBe(service);
        Setting(service, "OTEL_RESOURCE_ATTRIBUTES").ShouldBe("service.instance.id=$(POD_NAME)");
    }

    private static Node PostgresPod => Node.Read(File.ReadAllText(Path.Combine(System, "deploy", "platform.yaml")))
        .Single(d => d["kind"].Text == "Deployment" && d["metadata"]["name"].Text == "postgres")["spec"]["template"]["spec"];
    private static Node Postgres(string container) => PostgresPod["containers"].Items.Single(c => c["name"].Text == container);
    private static string? Claim(string container, string mount)
    {
        Postgres(container)["volumeMounts"].Items.ShouldContain(m => m["name"].Text == mount);
        return PostgresPod["volumes"].Items.Single(v => v["name"].Text == mount)["persistentVolumeClaim"]["claimName"].Text;
    }

    private static Node[] Render()
    {
        var start = new ProcessStartInfo("helm") { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in (string[])["template", "shop", Path.Combine(System, "deploy", "chart"), "-n", "shop"]) start.ArgumentList.Add(argument);
        foreach (var service in ServiceHosts.All) { start.ArgumentList.Add("--set-string"); start.ArgumentList.Add($"services.{service.Data}.tag=test"); }
        using var helm = Process.Start(start)!;
        var error = helm.StandardError.ReadToEndAsync();
        var output = helm.StandardOutput.ReadToEnd();
        helm.WaitForExit();
        return helm.ExitCode == 0 ? Node.Read(output) : throw new InvalidOperationException(error.Result);
    }

    private static string FindSystem()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
            if (File.Exists(Path.Combine(folder.FullName, "ShopFlow.slnx"))) return folder.FullName;
        throw new DirectoryNotFoundException("ShopFlow.slnx");
    }
}
