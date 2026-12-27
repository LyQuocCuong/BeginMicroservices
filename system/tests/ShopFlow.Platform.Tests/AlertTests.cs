using System.Text.RegularExpressions;
using ShopFlow.Tests;

namespace ShopFlow.Platform.Tests;

/// <summary>An alert that does not say what to do is a noise. Whether the rules fire at the right time: AlertRuleTests, with the real Prometheus.</summary>
public sealed class AlertTests
{
    private static string Read(string file) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, file));

    public static TheoryData<string, string, string> Alerts
    {
        get
        {
            var data = new TheoryData<string, string, string>();
            foreach (var file in (string[])["rules/slo.yml", "rules/causes.yml"])
                foreach (var rule in ContractFile.Parse(Read(file))["groups"]!.AsArray().SelectMany(g => g!["rules"]!.AsArray()).Where(r => r!["alert"] is not null))
                    data.Add((string)rule!["alert"]!, (string)rule["labels"]!["severity"]!, (string)rule["annotations"]!["runbook"]!);
            return data;
        }
    }

    [Theory, MemberData(nameof(Alerts))]
    public void Every_alert_has_its_section_in_the_runbook(string alert, string severity, string runbook)
    {
        runbook.ShouldBe($"docs/runbook.md#{alert.ToLowerInvariant()}");
        Regex.IsMatch(Read("runbook.md"), $"^## {alert}\r?$", RegexOptions.Multiline).ShouldBeTrue($"there is no \"## {alert}\" in the runbook");
        severity.ShouldBeOneOf("page", "ticket", "heartbeat");
    }

    /// <summary>A cause that hurts nobody can wait until nine. When a customer suffers, one of the promises says so.</summary>
    [Fact]
    public void Only_a_broken_promise_wakes_somebody_up() =>
        Alerts.Where(a => a.Data.Item2 == "page").Select(a => a.Data.Item1).Distinct().ShouldAllBe(name => name.StartsWith("Slo"));
}
