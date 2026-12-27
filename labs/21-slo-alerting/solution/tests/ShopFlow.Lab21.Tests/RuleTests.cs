using System.Text.RegularExpressions;
using ShopFlow.Slos;

namespace ShopFlow.Lab21.Tests;

/// <summary>
/// The real rules in the real PromQL engine, with time that takes no time: promtool runs days in milliseconds.
/// Every "x" in a series is one minute.
/// </summary>
public sealed class RuleTests(RuleTests.Promtool promtool) : IClassFixture<RuleTests.Promtool>
{
    public sealed class Promtool : IAsyncDisposable
    {
        private readonly Tool _tool = new("prom/prometheus:v3.17.0", "observability/rules/slo.yml");
        public Task<string> RunAsync(string? input, params string[] command) => _tool.RunAsync(input, ["promtool", .. command]);
        public ValueTask DisposeAsync() => _tool.DisposeAsync();
    }

    private const string Page = "CheckoutBurnsBudget\",severity=\"page", Ticket = "CheckoutBurnsBudget\",severity=\"ticket", Gone = "CheckoutNoData\",severity=\"page";

    /// <summary>Good and bad checkouts as promtool writes them ("0+594x60": 594 more per minute, 60 times), and what must (not) ring when.</summary>
    private async Task ExpectAsync(string good, string bad, params (string Alert, string At, bool Rings)[] expected)
    {
        var series = (string result, string values) => $$"""      - { series: 'shopflow_sli_events_total{slo="checkout",result="{{result}}"}', values: '{{values}}' }""";
        var tests = expected.Select(e => $$"""      - { expr: 'count(ALERTS{alertname="{{e.Alert}}",alertstate="firing"}) > bool 0 or vector(0)', eval_time: {{e.At}}, exp_samples: [{ labels: '{}', value: {{(e.Rings ? 1 : 0)}} }] }""");
        var file = $"/tmp/{Guid.NewGuid():N}.yml";
        await promtool.RunAsync($"""
            rule_files: [/tmp/slo.yml]
            evaluation_interval: 1m
            tests:
              - interval: 1m
                input_series:
            {series("good", good)}
            {series("bad", bad)}
                promql_expr_test:
            {string.Join('\n', tests)}
            """.ReplaceLineEndings("\n"), "test", "rules", file);
    }

    [Fact]
    public async Task The_file_is_valid_and_is_what_the_code_writes()
    {
        (await File.ReadAllTextAsync(Lab.File("observability/rules/slo.yml"), TestContext.Current.CancellationToken)).ReplaceLineEndings("\n")
            .ShouldBe(RuleWriter.Write(Slo.All), "run: dotnet run --project src/ShopFlow.Drill -- rules");
        await promtool.RunAsync(null, "check", "rules", "/tmp/slo.yml");
    }

    [Fact]
    public Task A_normal_day_is_quiet() =>
        ExpectAsync("0+10000x4400", "0+2x4400", (Page, "3d", false), (Ticket, "3d", false), (Gone, "3d", false));

    [Fact]
    public Task A_total_outage_of_two_minutes_calls_at_once_and_is_over_soon() =>
        // a quiet day, then two minutes in which nothing works, then all is well again
        ExpectAsync("0+600x1440 864000x2 864600+600x120", "0+0x1440 600 1200 1200x121", (Page, "1440m", false), (Page, "1442m", true), (Page, "1450m", false));

    [Fact]
    public Task A_slow_burn_makes_a_ticket_and_wakes_nobody_up() =>
        // 0.5% fail: five times too much. Gone unnoticed, the budget would be empty after 6 days
        ExpectAsync("0+1000x1440 1440995+995x1440", "0+0x1440 5+5x1440", (Ticket, "1500m", false), (Ticket, "2520m", true), (Page, "2520m", false), (Page, "2880m", false));

    [Fact]
    public Task Three_errors_in_an_empty_shop_are_no_reason_to_get_up() =>
        ExpectAsync("0+1x600 600x3 601+1x100", "0+0x600 1+1x2 3x101", (Page, "602m", false), (Page, "605m", false), (Page, "630m", false));

    [Fact]
    public Task An_empty_shop_that_is_really_broken_still_calls() =>
        ExpectAsync("0+1x600 600x60", "0+0x600 1+1x60", (Page, "605m", false), (Page, "615m", true));

    [Fact]
    public Task A_service_that_says_nothing_at_all_is_not_a_healthy_one() =>
        ExpectAsync("0+600x60 _x60", "0+0x60 _x60", (Gone, "60m", false), (Gone, "67m", true), (Page, "67m", false));

    [Fact]
    public void Every_alert_says_what_to_do_now()
    {
        var alerts = RuleWriter.Write(Slo.All);
        var runbooks = Regex.Matches(alerts, "runbook: (.+)").Select(m => m.Groups[1].Value.Trim()).ToList();
        runbooks.Count.ShouldBe(Regex.Count(alerts, "- alert: "));
        foreach (var name in Regex.Matches(alerts, "- alert: (\\w+)").Select(m => m.Groups[1].Value).Distinct())
            runbooks.Distinct().Select(r => File.ReadAllText(Lab.File(r))).ShouldContain(text => text.Contains($"`{name}`"), $"no runbook mentions {name}");
    }
}
