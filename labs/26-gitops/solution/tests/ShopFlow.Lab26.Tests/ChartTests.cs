namespace ShopFlow.Lab26.Tests;

/// <summary>One chart for every service in every environment.</summary>
public sealed class ChartTests
{
    private static Node Kind(Node[] documents, string kind) => documents.FirstOrDefault(d => d["kind"].Text == kind) ?? new Node(null);

    [Fact]
    public void Every_service_runs_in_both_environments() =>
        Deploy.Applications.ShouldBe([("production", "catalog"), ("production", "ordering"), ("staging", "catalog"), ("staging", "ordering")]);

    [Fact]
    public void The_database_changes_before_the_new_pods_start()
    {
        foreach (var environment in new[] { "staging", "production" })
        {
            var job = Kind(Deploy.Render(environment, "ordering"), "Job");
            job["metadata"]["annotations"]["argocd.argoproj.io/hook"].Text.ShouldBe("PreSync");
            job["metadata"]["annotations"]["argocd.argoproj.io/hook-delete-policy"].Text.ShouldBe("BeforeHookCreation", "a Job cannot be changed, so the old one has to go first");
        }
    }

    [Fact]
    public void The_job_and_the_pods_use_the_same_image()
    {
        var rendered = Deploy.Render("production", "ordering");
        string? Image(string kind) => Kind(rendered, kind)["spec"]["template"]["spec"]["containers"][0]["image"].Text;
        Image("Job").ShouldBe(Image("Deployment"));
    }

    [Fact]
    public void A_service_without_a_database_has_nothing_to_migrate() => Kind(Deploy.Render("production", "catalog"), "Job").Exists.ShouldBeFalse();

    [Theory]
    [InlineData("ordering")]
    [InlineData("catalog")]
    public void Staging_differs_from_production_only_where_it_may(string service)
    {
        string[] allowed = ["/spec/replicas", "/nodePort", "/image", "/env/0/value", "/env/1/value"];
        string[] Lines(string environment) => Deploy.Render(environment, service).SelectMany(d => d.Lines(d["kind"].Text!)).Where(l => !allowed.Any(a => l.Split(" = ")[0].EndsWith(a))).ToArray();
        Lines("staging").ShouldBe(Lines("production"), "what staging does not have, staging cannot test");
    }

    [Fact]
    public void Nobody_can_deploy_latest() => Deploy.Helm("production", "ordering", "--set", "image.tag=latest").ExitCode.ShouldNotBe(0);

    [Fact]
    public void A_misspelled_setting_stops_the_release()
    {
        var (exitCode, output) = Deploy.Helm("production", "ordering", "--set", "replica=5");
        exitCode.ShouldNotBe(0);
        output.ShouldContain("replica");
    }
}
