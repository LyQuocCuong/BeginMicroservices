using System.Globalization;
using System.Text;

namespace ShopFlow.Slos;

/// <summary>
/// Writes the Prometheus rules of every SLO. By hand it would be 11 recording rules and 5 alerts for each,
/// with the same numbers over and over. Tools such as Sloth and Pyrra do the same.
/// </summary>
public static class RuleWriter
{
    public const string Metric = "shopflow_sli_events_total";

    /// <summary>
    /// At night there are few customers. One failed checkout of 20 is an error ratio of 5%, a burn rate of 50 - and no reason to get up.
    /// So an alert needs this many bad events, too. It counts the BAD ones: a limit on all traffic would be blind when customers stay away.
    /// </summary>
    public const int FewestBadEvents = 10;

    public static string Write(IEnumerable<Slo> slos)
    {
        var yaml = new StringBuilder("# Written by \"dotnet run --project src/ShopFlow.Drill -- rules\". Do not edit, change RuleWriter.cs instead.\ngroups:\n");
        foreach (var slo in slos)
        {
            yaml.Append($"  - name: slo-{slo.Name}\n    rules:\n");
            foreach (var window in Windows) Record(yaml, slo, $"slo:sli_bad:ratio_rate{Short(window)}", BadRatio(slo, Short(window)));
            foreach (var window in BurnAlert.All.Select(a => a.Long)) Record(yaml, slo, $"slo:sli_bad:increase{Short(window)}", BadEvents(slo, Short(window)));
            // The window is a label, too. Without it, two of these are the same alert to Prometheus, and it refuses the second one.
            foreach (var alert in BurnAlert.All) Alert(yaml, slo, $"{Title(slo)}BurnsBudget", Burning(slo, alert), $"severity: {alert.Severity}, window: {Short(alert.Long)}",
                $"{slo.Promise}: {Number(alert.BudgetShare * 100)}% of the 30-day budget spent within {Short(alert.Long)}");
            Alert(yaml, slo, $"{Title(slo)}NoData", NoData(slo), "severity: page", $"{slo.Promise}: nobody has told us anything for 5 minutes");
        }
        return yaml.ToString();
    }

    /// <summary>The part of the events that went wrong, over a window.</summary>
    public static string BadRatio(Slo slo, string window) =>
        $"sum(rate({Metric}{{slo=\"{slo.Name}\",result=\"bad\"}}[{window}])) / sum(rate({Metric}{{slo=\"{slo.Name}\"}}[{window}]))";

    private static string BadEvents(Slo slo, string window) => $"sum(increase({Metric}{{slo=\"{slo.Name}\",result=\"bad\"}}[{window}]))";

    /// <summary>The long window says that it matters. The short one says that it still goes on, so the alert ends soon after the errors do.</summary>
    private static string Burning(Slo slo, BurnAlert alert)
    {
        var limit = $"{Number(alert.Threshold)} * {Number(slo.ErrorBudget)}";
        return $"slo:sli_bad:ratio_rate{Short(alert.Long)}{{slo=\"{slo.Name}\"}} > {limit}"
            + $" and slo:sli_bad:ratio_rate{Short(alert.Short)}{{slo=\"{slo.Name}\"}} > {limit}"
            + $" and slo:sli_bad:increase{Short(alert.Long)}{{slo=\"{slo.Name}\"}} >= {FewestBadEvents}";
    }

    /// <summary>A dead service sends no errors. The ratio is then "no value", which is not greater than anything, and every alert above is silent.</summary>
    private static string NoData(Slo slo) => $"absent_over_time({Metric}{{slo=\"{slo.Name}\"}}[5m])";

    public static IEnumerable<TimeSpan> Windows => BurnAlert.All.SelectMany(a => new[] { a.Short, a.Long }).Distinct().Order();

    private static void Record(StringBuilder yaml, Slo slo, string name, string expression) =>
        yaml.Append($"      - record: {name}\n        labels: {{ slo: {slo.Name} }}\n        expr: {expression}\n");

    private static void Alert(StringBuilder yaml, Slo slo, string name, string expression, string labels, string summary) => yaml.Append($"""
              - alert: {name}
                expr: {expression}
                labels: {"{"} {labels}, slo: {slo.Name} {"}"}
                annotations:
                  summary: "{summary}"
                  runbook: docs/runbooks/{slo.Name}.md

        """.ReplaceLineEndings("\n"));

    private static string Title(Slo slo) => char.ToUpperInvariant(slo.Name[0]) + slo.Name[1..];
    private static string Number(double value) => Math.Round(value, 6).ToString(CultureInfo.InvariantCulture);

    /// <summary>The way Prometheus writes a time: 5m, 6h, 3d.</summary>
    public static string Short(TimeSpan time) => time.TotalDays >= 1 ? $"{time.TotalDays}d" : time.TotalHours >= 1 ? $"{time.TotalHours}h" : $"{time.TotalMinutes}m";
}
