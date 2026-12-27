using ShopFlow.Drill;
using ShopFlow.Slos;

try
{
    switch (args.FirstOrDefault())
    {
        case "rules": await WriteRulesAsync(); break;
        case "history": await History.ImportAsync(); break;
        case "backtest": await Backtest.RunAsync(); break;
        case "page": await PagerDrill.RunAsync(); break;
        case "run": await PagerDrill.SteadyAsync(); break;
        default:
            Console.WriteLine("""
                rules        write observability/rules/slo.yml from RuleWriter.cs, and let Prometheus read it
                history      make up a month of ShopFlow, with six incidents, and put it into Prometheus
                backtest     run the old rules, two popular ones and the new ones over that month: who would have called, and when?
                page         live: the checkout breaks. How long until the phone rings?
                run          a healthy shop with steady traffic, until Ctrl+C; look at http://localhost:22100
                """);
            break;
    }
}
catch (Exception e) when (e is InvalidOperationException or HttpRequestException) { Console.WriteLine($"Stopped: {e.Message}"); Environment.ExitCode = 1; }

static async Task WriteRulesAsync()
{
    await File.WriteAllTextAsync(Lab.File("observability/rules/slo.yml"), RuleWriter.Write(Slo.All));
    foreach (var slo in Slo.All)
    {
        Console.WriteLine($"{slo.Name}: {slo.Objective:P1} good. A total outage may last {slo.TotalOutageAllowed.TotalMinutes:0.0} minutes in 30 days.");
        foreach (var alert in BurnAlert.All)
            Console.WriteLine($"  {alert.Severity,-6}  burn rate {alert.Threshold,4:0.0} = more than {alert.Threshold * slo.ErrorBudget,6:P2} bad in {RuleWriter.Short(alert.Long)} and in {RuleWriter.Short(alert.Short)}");
    }
    await Lab.DockerAsync("compose", "exec", "-T", "prometheus", "promtool", "check", "rules", "/etc/prometheus/rules/slo.yml");
    await Lab.DockerAsync("compose", "kill", "-s", "SIGHUP", "prometheus");
    Console.WriteLine("Written to observability/rules/slo.yml. Prometheus has read it: http://localhost:22190/alerts");
}
