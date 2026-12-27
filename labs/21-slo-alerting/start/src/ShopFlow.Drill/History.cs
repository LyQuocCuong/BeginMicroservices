using System.Globalization;

namespace ShopFlow.Drill;

/// <param name="Day">0 = the first day of the month.</param>
public sealed record Incident(string Name, int Day, TimeSpan At, TimeSpan Lasts, bool CustomersHurt = true)
{
    public DateTimeOffset Start => History.Start.AddDays(Day) + At;
    public DateTimeOffset End => Start + Lasts;
}

/// <summary>
/// A made-up month of ShopFlow: 30 days of customers, six incidents, and 12 instances that sweat every night.
/// The numbers are invented, but always the same. What is real is the engine that judges the rules: Prometheus itself.
/// </summary>
public static class History
{
    /// <summary>30 whole days (UTC). They end more than 3 hours ago, because the newest hours of Prometheus cannot be filled from outside.</summary>
    public static readonly DateTimeOffset End = new(DateTimeOffset.UtcNow.AddHours(-3).Date, TimeSpan.Zero);
    public static readonly DateTimeOffset Start = End.AddDays(-30);

    public static readonly Incident
        BadDeploy = new("Bad deploy: 3% fail, 2 h", 3, TimeSpan.FromHours(10), TimeSpan.FromHours(2)),
        SlowBurn = new("Slow burn: 0.5% fail, 30 h", 8, TimeSpan.FromHours(8), TimeSpan.FromHours(30)),
        Nobody = new("Night: 3 fail, nobody else there", 13, TimeSpan.FromHours(3), TimeSpan.FromMinutes(1), CustomersHurt: false),
        ShortOutage = new("Outage: 100% fail, 1 min", 16, TimeSpan.FromHours(15), TimeSpan.FromMinutes(1)),
        Stuck = new("Orders stuck, HTTP all fine, 40 min", 21, TimeSpan.FromHours(11), TimeSpan.FromMinutes(40)),
        Gone = new("Service gone, no metrics, 20 min", 26, TimeSpan.FromHours(14), TimeSpan.FromMinutes(20));

    public static readonly IReadOnlyList<Incident> Incidents = [BadDeploy, SlowBurn, Nobody, ShortOutage, Stuck, Gone];

    private const double UsualFailures = 0.0002;                        // 1 of 5,000, also on a good day

    public static async Task ImportAsync()
    {
        Directory.CreateDirectory(Lab.File("out"));
        await using (var file = new StreamWriter(Lab.File("out/history.om")) { NewLine = "\n" })
        {
            WriteSli(file);
            WriteMachines(file);
            file.WriteLine("# EOF");
        }
        Console.WriteLine($"Written: {new FileInfo(Lab.File("out/history.om")).Length / 1_000_000} MB, {Start:yyyy-MM-dd} to {End:yyyy-MM-dd} UTC. Prometheus reads it, that takes a moment ...");

        // A second import must not mix with the first one.
        using (var delete = await Lab.Http.PostAsync($"{Lab.Prometheus}/api/v1/admin/tsdb/delete_series?match[]={Uri.EscapeDataString("{job=\"history\"}")}", null)) delete.EnsureSuccessStatusCode();
        await Lab.DockerAsync("compose", "exec", "-T", "prometheus", "promtool", "tsdb", "create-blocks-from", "openmetrics", "--max-block-duration=1d", "--quiet", "/out/history.om", "/prometheus");
        await Lab.DockerAsync("compose", "restart", "prometheus");      // or wait: it looks for new blocks every now and then
        for (var tries = 0; ; tries++)
        {
            try { if (await Lab.ValueAsync($"count(shopflow_sli_events_total{{job=\"history\"}} @ {End.AddMinutes(-1).ToUnixTimeSeconds()})") == 4) break; }
            catch (HttpRequestException) { }
            if (tries == 60) throw new InvalidOperationException("Prometheus does not show the history. See: docker compose logs prometheus");
            await Task.Delay(1000);
        }
        Console.WriteLine("Done. Dashboard: http://localhost:22100");
    }

    /// <summary>Customers per second: busy in the evening, almost nobody between 1 and 6.</summary>
    private static double CustomersPerSecond(DateTimeOffset at)
    {
        var hour = at.TimeOfDay.TotalHours;
        return hour is >= 1 and < 6 ? 0.02 : 0.3 + 2.7 * Math.Pow(Math.Sin(Math.PI * ((hour + 18) % 24) / 24), 2);
    }

    private static void WriteSli(TextWriter file)
    {
        const int step = 30;
        var random = new Random(21);
        var (names, totals) = (new[] { "checkout\",result=\"good", "checkout\",result=\"bad", "confirmation\",result=\"good", "confirmation\",result=\"bad" }, new long[4]);
        var lines = names.Select(_ => new List<string>()).ToArray();
        var stuck = 0L;
        var waiting = new Queue<long>();                                // the orders of the last 2 minutes, per step

        for (var at = Start; at < End; at = at.AddSeconds(step))
        {
            if (During(Gone, at)) continue;                             // nobody there to count
            var customers = Whole(CustomersPerSecond(at) * step);
            var failing = During(BadDeploy, at) ? 0.03 : During(SlowBurn, at) ? 0.005 : During(ShortOutage, at) ? 1 : UsualFailures;
            var failed = Enumerable.Range(0, (int)customers).LongCount(_ => random.NextDouble() < failing);
            if (at == Nobody.Start) (customers, failed) = (3, 3);
            totals[0] += customers - failed;
            totals[1] += failed;

            var orders = customers - failed;
            waiting.Enqueue(During(Stuck, at) ? orders : 0);
            if (!During(Stuck, at)) totals[2] += orders;                // the others get their answer at once
            if (waiting.Count > 4) { stuck = waiting.Dequeue(); totals[3] += stuck; }

            for (var i = 0; i < 4; i++) lines[i].Add($"{at.ToUnixTimeSeconds()}");
            for (var i = 0; i < 4; i++) lines[i][^1] = $"{totals[i]} {lines[i][^1]}";
        }

        file.WriteLine("# TYPE shopflow_sli_events counter");
        for (var i = 0; i < 4; i++)
            foreach (var line in lines[i]) file.WriteLine($"shopflow_sli_events_total{{job=\"history\",slo=\"{names[i]}\"}} {line}");

        // 0.6 customers in this step means: one in six of ten times.
        long Whole(double expected) => (long)expected + (random.NextDouble() < expected % 1 ? 1 : 0);
    }

    /// <summary>Reports, backups and imports run at night. The machines work hard, which is what we pay them for.</summary>
    private static void WriteMachines(TextWriter file)
    {
        var instances = new[] { "catalog", "inventory", "ordering", "payment", "report", "search" }.SelectMany(s => new[] { $"{s}-1", $"{s}-2" }).ToArray();
        foreach (var (metric, usual, high, perNight, minutes, seed) in new[] { ("shopflow_cpu_ratio", 0.35, 0.93, 4.5, 7, 1), ("shopflow_memory_ratio", 0.6, 0.9, 0.5, 20, 2) })
        {
            var random = new Random(seed);
            file.WriteLine($"# TYPE {metric} gauge");
            foreach (var instance in instances)
            {
                var busyUntil = Start;
                for (var at = Start; at < End; at = at.AddMinutes(1))
                {
                    if (at.Hour is >= 1 and < 6 && at > busyUntil && random.NextDouble() < perNight / 300) busyUntil = at.AddMinutes(random.Next(3, minutes * 2));
                    var value = (at < busyUntil ? high : usual) + random.NextDouble() * 0.05;
                    file.WriteLine($"{metric}{{job=\"history\",instance=\"{instance}\"}} {value.ToString("0.000", CultureInfo.InvariantCulture)} {at.ToUnixTimeSeconds()}");
                }
            }
        }
    }

    private static bool During(Incident incident, DateTimeOffset at) => at >= incident.Start && at < incident.End;
}
