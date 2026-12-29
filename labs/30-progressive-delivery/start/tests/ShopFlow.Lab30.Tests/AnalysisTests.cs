using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;

namespace ShopFlow.Lab30.Tests;

/// <summary>
/// The queries of k8s/analysis.yaml against a real Prometheus, with the numbers of releases that went well and badly.
/// A query with a typing error returns nothing, and that is something you want to know before the next release.
/// </summary>
public sealed class AnalysisTests(PrometheusTool tool) : IClassFixture<PrometheusTool>
{
    //                    checkouts per minute: old paid, old refused | new paid, new refused, new errors
    [Theory]
    [InlineData("a good release",                 9200, 800,   460, 40, 0,    "Successful")]
    [InlineData("a release that crashes",         9200, 800,   440, 36, 24,   "Failed")]
    [InlineData("a release that refuses cards",   9200, 800,   422, 78, 0,    "Failed")]
    [InlineData("a good release, but a bank is down for everybody", 5000, 5000, 250, 250, 0, "Successful")]
    [InlineData("a good release in the night",    460, 40,     23, 2, 0,      "Inconclusive")]
    [InlineData("nobody came",                    9200, 800,   0, 0, 0,       "Inconclusive")]
    public async Task What_happens_to(string release, int oldPaid, int oldRefused, int newPaid, int newRefused, int newErrors, string verdict)
    {
        var template = Directory.GetFiles(Path.Combine(Lab.Root, "k8s"), "*.yaml").Where(f => !f.EndsWith("argo-rollouts.yaml")).SelectMany(f => Node.Read(File.ReadAllText(f)))
            .FirstOrDefault(d => d["kind"].Text == "AnalysisTemplate").ShouldNotBeNull("there is no AnalysisTemplate");
        var results = new List<string>();
        foreach (var metric in template["spec"]["metrics"].Items)
        {
            var query = metric["provider"]["prometheus"]["query"].Text!.Replace("{{args.canary}}", "new").Replace("{{args.stable}}", "old");
            var value = await tool.AskAsync(query, new()
            {
                ["checkout_payments_total{outcome=\"paid\",pod_hash=\"old\"}"] = oldPaid,
                ["checkout_payments_total{outcome=\"refused\",pod_hash=\"old\"}"] = oldRefused,
                ["checkout_payments_total{outcome=\"paid\",pod_hash=\"new\"}"] = newPaid,
                ["checkout_payments_total{outcome=\"refused\",pod_hash=\"new\"}"] = newRefused,
                [Http("old", 200)] = oldPaid + oldRefused,
                [Http("new", 200)] = newPaid + newRefused,
                [Http("new", 500)] = newErrors,
            });
            results.Add(Holds(metric["failureCondition"].Text, value) ? "Failed" : Holds(metric["successCondition"].Text, value) ? "Successful" : metric["failureCondition"].Exists ? "Inconclusive" : "Failed");
        }
        var worst = results.Contains("Failed") ? "Failed" : results.Contains("Inconclusive") ? "Inconclusive" : "Successful";
        worst.ShouldBe(verdict, $"{release}: {string.Join(", ", results)}");
    }

    private static string Http(string pods, int status) => $"http_server_request_duration_seconds_count{{http_route=\"/checkout\",pod_hash=\"{pods}\",http_response_status_code=\"{status}\"}}";

    /// <summary>Understands "len(result) > 0 &amp;&amp; result[0] >= 0.96", which is all that we use.</summary>
    private static bool Holds(string? condition, double? value)
    {
        if (condition is null || value is null) return false;
        var match = Regex.Match(condition, @"result\[0\] (>=|<=|<|>) ([\d.]+)$");
        match.Success.ShouldBeTrue($"this test does not understand the condition: {condition}");
        var border = double.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
        return match.Groups[1].Value switch { ">=" => value >= border, "<=" => value <= border, "<" => value < border, _ => value > border };
    }
}

/// <summary>A Prometheus that gets its numbers from a file instead of a shop.</summary>
public sealed class PrometheusTool : IAsyncLifetime
{
    private readonly IContainer container = new ContainerBuilder("prom/prometheus:v3.17.0").WithEntrypoint("sleep").WithCommand("600").Build();
    public async ValueTask InitializeAsync() => await container.StartAsync(TestContext.Current.CancellationToken);
    public ValueTask DisposeAsync() => container.DisposeAsync();

    /// <param name="perMinute">How much each counter grows in a minute.</param>
    public async Task<double?> AskAsync(string query, Dictionary<string, int> perMinute)
    {
        // promtool wants to know the right answer and complains when it gets another one. We ask with a wrong one and read the complaint.
        var series = perMinute.Select(s => $"      - {{ series: '{s.Key}', values: '0+{(s.Value / 12.0).ToString(CultureInfo.InvariantCulture)}x60' }}\n");
        var test = $"tests:\n  - interval: 5s\n    input_series:\n{string.Concat(series)}    promql_expr_test:\n      - expr: |\n          {query.Trim().ReplaceLineEndings("\n").Replace("\n", "\n          ")}\n        eval_time: 4m\n        exp_samples: [{{ labels: 'nothing', value: -1 }}]\n";
        var name = $"/tmp/{Guid.NewGuid():N}.yml";
        await container.CopyAsync(System.Text.Encoding.UTF8.GetBytes(test), name, ct: TestContext.Current.CancellationToken);
        var result = await container.ExecAsync(["promtool", "test", "rules", name], TestContext.Current.CancellationToken);
        var got = Regex.Match(result.Stdout + result.Stderr, @"got:\s*(nil|\{.*\} (\S+))");
        got.Success.ShouldBeTrue($"promtool did not understand the question:\n{result.Stdout}{result.Stderr}");
        if (got.Groups[1].Value == "nil" || got.Groups[2].Value == "NaN") return null;
        return double.Parse(got.Groups[2].Value, CultureInfo.InvariantCulture);
    }
}
