using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using ShopFlow.Slos;
using YamlDotNet.RepresentationModel;

namespace ShopFlow.Drill;

/// <param name="Expression">Uses raw metrics only: recording rules have no past, so their names are replaced by what they stand for.</param>
public sealed record Rule(string Name, string Severity, string Expression, TimeSpan For);

public sealed record Firing(Rule Rule, string Series, DateTimeOffset From, DateTimeOffset To);

/// <summary>Would these alerts have been any good last month? Asked before they wake up anybody.</summary>
public static partial class Backtest
{
    private const int Step = 30;
    private static readonly TimeSpan Aftermath = TimeSpan.FromMinutes(15);     // an alert so soon after an incident still belongs to it

    public static async Task RunAsync()
    {
        var clock = Stopwatch.StartNew();
        if (await Lab.ValueAsync($"count(shopflow_sli_events_total{{job=\"history\"}} @ {History.End.AddMinutes(-1).ToUnixTimeSeconds()})") is null)
            throw new InvalidOperationException("There is no history yet. First: dotnet run --project src/ShopFlow.Drill -- history");

        var ratio = (string window) => RuleWriter.BadRatio(Slo.Checkout, window);
        (string Name, List<Rule> Rules)[] strategies =
        [
            ("old rules", Read("observability/old-rules.yml")),
            ("over 0.1% in 10 min", [new("TooManyErrors", "page", $"{ratio("10m")} > 0.001", TimeSpan.Zero)]),
            ("one window, 1 h", [new("Burning", "page", $"{ratio("1h")} > 14.4 * 0.001", TimeSpan.Zero)]),
            ("SLO rules", Read("observability/rules/slo.yml")),
        ];

        var results = new List<(string Name, List<Firing> Firings)>();
        foreach (var (name, rules) in strategies) results.Add((name, [.. (await Task.WhenAll(rules.Select(FiringsAsync))).SelectMany(f => f)]));

        Console.WriteLine($"Judged by Prometheus every {Step} s, {History.Start:yyyy-MM-dd} to {History.End:yyyy-MM-dd} UTC.\n");
        Print("", strategies.Select(s => s.Name));
        Print("Calls to the phone in 30 days", results.Select(r => $"{Calls(r.Firings).Count}"));
        Print("  of these, no customer was hurt", results.Select(r => $"{Calls(r.Firings).Count(c => !History.Incidents.Any(i => i.CustomersHurt && Belongs(c, i)))}"));
        Print("  in the worst night", results.Select(r => $"{Calls(r.Firings).Where(c => c.From.Hour < 6).GroupBy(c => c.From.Date).Select(g => g.Count()).DefaultIfEmpty().Max()}"));

        Console.WriteLine("\nFirst message after the start of the incident -> silent again after its end");
        foreach (var incident in History.Incidents) Print(incident.Name, results.Select(r => Verdict(r.Firings, incident)));

        Console.WriteLine("\nWhat the SLO rules would have said (UTC)");
        foreach (var firing in results[^1].Firings.OrderBy(f => f.From))
            Console.WriteLine($"  {firing.From:MM-dd HH:mm:ss}  {firing.Rule.Severity,-6}  {firing.Rule.Name,-24} for {Human(firing.To - firing.From)}");

        Console.WriteLine("\nBudget of the 30 days that each incident has eaten");
        foreach (var slo in Slo.All)
        {
            foreach (var incident in History.Incidents)
                if (await SpentAsync(slo, incident.Start.AddSeconds(-Step), incident.End.AddMinutes(3)) is > 0.005 and var spent) Console.WriteLine($"  {slo.Name,-13} {spent,6:P1}  {incident.Name}");
            Console.WriteLine($"  {slo.Name,-13} {await SpentAsync(slo, History.Start, History.End),6:P1}  the whole month");
        }
        Console.WriteLine($"\nTook {clock.Elapsed.TotalSeconds:0} s.");
    }

    /// <summary>Reads the alerts of a rule file, and puts the recording rules of the same file into them.</summary>
    private static List<Rule> Read(string file)
    {
        var yaml = new YamlStream();
        using (var reader = new StreamReader(Lab.File(file))) yaml.Load(reader);
        var rules = ((YamlSequenceNode)yaml.Documents[0].RootNode["groups"]).SelectMany(g => (YamlSequenceNode)g["rules"]).Cast<YamlMappingNode>().ToList();
        var recorded = rules.Where(r => Text(r, "record") is not null).ToDictionary(r => $"{Text(r, "record")}{{slo=\"{Text((YamlMappingNode)r["labels"], "slo")}\"}}", r => $"({Text(r, "expr")})");
        return [.. rules.Where(r => Text(r, "alert") is not null).Select(r => new Rule(Text(r, "alert")!, Text((YamlMappingNode)r["labels"], "severity")!,
            RecordedName().Replace(Text(r, "expr")!, m => recorded.GetValueOrDefault(m.Value) ?? throw new InvalidOperationException($"{file} uses {m.Value}, but does not record it")),
            Time(Text(r, "for"))))];
    }

    [GeneratedRegex("""slo:[a-z0-9_:]+\{slo="\w+"\}""")]
    private static partial Regex RecordedName();

    /// <summary>The same as Prometheus does it: a rule fires once it has been true for its "for", and stops the moment it is not true.</summary>
    private static async Task<List<Firing>> FiringsAsync(Rule rule)
    {
        var firings = new List<Firing>();
        foreach (var (series, moments) in await Lab.MomentsAsync(rule.Expression, History.Start, History.End, Step))
            for (int first = 0, i = 1; i <= moments.Count; i++)
            {
                if (i < moments.Count && moments[i] - moments[i - 1] == Step) continue;
                var (from, to) = (DateTimeOffset.FromUnixTimeSeconds(moments[first]) + rule.For, DateTimeOffset.FromUnixTimeSeconds(moments[i - 1] + Step));
                if (from < to) firings.Add(new(rule, series, from, to));
                first = i;
            }
        return firings;
    }

    /// <summary>The phone rings once per alert name (and per instance, for the old rules), as long as the firings overlap.</summary>
    private static List<Firing> Calls(List<Firing> firings)
    {
        var calls = new List<Firing>();
        foreach (var firing in firings.Where(f => f.Rule.Severity == "page").OrderBy(f => f.From))
        {
            var ringing = calls.FindIndex(c => c.Rule.Name == firing.Rule.Name && c.Series == firing.Series && c.To >= firing.From);
            if (ringing < 0) calls.Add(firing);
            else if (firing.To > calls[ringing].To) calls[ringing] = calls[ringing] with { To = firing.To };
        }
        return calls;
    }

    private static bool Belongs(Firing firing, Incident incident) =>
        firing.Rule.Name is not ("CpuHigh" or "MemoryHigh") && firing.From >= incident.Start && firing.From <= incident.End + Aftermath;

    private static string Verdict(List<Firing> all, Incident incident)
    {
        var firings = all.Where(f => Belongs(f, incident)).ToList();
        if (firings.Count == 0) return "-";
        var page = firings.Any(f => f.Rule.Severity == "page");
        var relevant = firings.Where(f => f.Rule.Severity == (page ? "page" : "ticket")).ToList();
        var silent = relevant.Max(f => f.To) - incident.End;
        return $"{(page ? "" : "ticket ")}{Human(relevant.Min(f => f.From) - incident.Start)} -> {(silent > TimeSpan.Zero ? Human(silent) : "before")}";
    }

    /// <summary>Counts exactly: the counter at the end minus the counter just before the start. increase() would estimate at the edges.</summary>
    private static async Task<double?> SpentAsync(Slo slo, DateTimeOffset from, DateTimeOffset to)
    {
        var (bad, all) = ($"sum({RuleWriter.Metric}{{job=\"history\",slo=\"{slo.Name}\",result=\"bad\"}}", $"sum({RuleWriter.Metric}{{job=\"history\",slo=\"{slo.Name}\"}}");
        var last = History.End.AddSeconds(-Step).ToUnixTimeSeconds();
        return await Lab.ValueAsync($"({bad} @ {Math.Min(to.ToUnixTimeSeconds(), last)}) - {bad} @ {from.ToUnixTimeSeconds()})) / ({all} @ {last}) * {(1 - slo.Objective).ToString("0.######", CultureInfo.InvariantCulture)})");
    }

    private static void Print(string title, IEnumerable<string> cells) => Console.WriteLine($"{title,-38}{string.Concat(cells.Select(c => $"{c,-24}"))}".TrimEnd());
    private static string Human(TimeSpan time) => time.TotalHours >= 2 ? $"{time.TotalHours:0.0} h" : time.TotalMinutes >= 2 ? $"{time.TotalMinutes:0.#} min" : $"{time.TotalSeconds:0} s";
    private static string? Text(YamlMappingNode node, string key) => node.Children.TryGetValue(key, out var value) ? ((YamlScalarNode)value).Value : null;
    private static TimeSpan Time(string? text) => text is null ? TimeSpan.Zero : TimeSpan.FromMinutes(int.Parse(text.TrimEnd('m'), CultureInfo.InvariantCulture));
}
