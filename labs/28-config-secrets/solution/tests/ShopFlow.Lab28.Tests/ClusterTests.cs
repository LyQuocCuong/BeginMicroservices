using System.Text.RegularExpressions;

namespace ShopFlow.Lab28.Tests;

/// <summary>Reads k8s/ and openbao/. The numbers in these files have to fit together, and nobody complains if they do not.</summary>
public sealed partial class ClusterTests
{
    private static readonly string[] Services = ["ordering", "catalog"];
    private static readonly string Configure = Lab.File("openbao/configure.sh");
    public static TheoryData<string> Names => new(Services);

    private static Node Find(string service, string kind) => Node.Read(Lab.File($"k8s/{service}.yaml")).FirstOrDefault(n => n["kind"].Text == kind) ?? throw new ShouldAssertException($"k8s/{service}.yaml has no {kind}");

    [Fact]
    public void No_password_in_Git()
    {
        foreach (var file in Directory.GetFiles(Path.Combine(Lab.Root, "k8s"), "*.yaml"))
        {
            var text = File.ReadAllText(file);
            Password().IsMatch(text).ShouldBeFalse(Path.GetFileName(file));
            Node.Read(text).ShouldAllBe(n => n["kind"].Text != "Secret", $"{Path.GetFileName(file)}: base64 is not encryption");
        }
    }

    [Theory, MemberData(nameof(Names))]
    public void One_refresh_may_fail_and_the_account_still_lives(string service)
    {
        var refresh = Seconds(Find(service, "ExternalSecret")["spec"]["refreshInterval"].Text!);
        var life = Seconds(Ttl("default_ttl"));
        // Kubelet (10 s in this cluster), the look at the file (5 s), and the time that the old pool stays (10 s).
        (2 * refresh + 25).ShouldBeLessThan(life);
    }

    [Fact]
    public void The_token_outlives_the_account() =>
        Seconds(Ttl("token_ttl")).ShouldBeGreaterThan(Seconds(Ttl("default_ttl")), "when a token ends, OpenBao revokes every account that it has fetched");

    [Theory, MemberData(nameof(Names))]
    public void A_service_can_only_ask_for_its_own_account(string service) =>
        AllowedPath().Matches(Lab.File($"openbao/{service}.hcl")).Select(m => m.Groups[1].Value).ShouldBe([$"database/creds/{service}"]);

    [Theory, MemberData(nameof(Names))]
    public void It_asks_with_its_own_name(string service)
    {
        var source = Find(service, "VaultDynamicSecret")["spec"];
        source["path"].Text!.Trim('/').ShouldBe($"database/creds/{service}");
        source["provider"]["auth"]["kubernetes"]["serviceAccountRef"]["name"].Text.ShouldBe(service);
    }

    [Theory, MemberData(nameof(Names))]
    public void Name_and_password_arrive_together_in_a_folder_that_follows_the_secret(string service)
    {
        Find(service, "ExternalSecret")["spec"]["target"]["template"]["data"].Keys.ShouldBe(["account.json"], "two files can be read at two moments");
        var pod = Find(service, "Deployment")["spec"]["template"]["spec"];
        pod["volumes"][0]["secret"]["secretName"].Text.ShouldBe(Find(service, "ExternalSecret")["spec"]["target"]["name"].Text);
        pod["containers"][0]["volumeMounts"][0]["subPath"].Exists.ShouldBeFalse("a subPath is never updated");
        foreach (var variable in pod["containers"][0]["env"].Items) variable["valueFrom"].Exists.ShouldBeFalse("an environment variable is never updated");
    }

    private static string Ttl(string name) => Regex.Match(Configure, $@"\b{name}=(\w+)").Groups[1].Value;
    private static int Seconds(string text) => Length().Matches(text).Sum(m => int.Parse(m.Groups[1].Value) * m.Groups[2].Value switch { "h" => 3600, "m" => 60, _ => 1 });

    [GeneratedRegex(@"(\d+)([hms])")] private static partial Regex Length();
    [GeneratedRegex(@"path\s+""([^""]+)""")] private static partial Regex AllowedPath();
    [GeneratedRegex(@"""?password""?\s*[=:]\s*""?[A-Za-z0-9!]", RegexOptions.IgnoreCase)] private static partial Regex Password();
}
