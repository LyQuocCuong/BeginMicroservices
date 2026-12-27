using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Npgsql;
using ShopFlow.Capacity;

namespace ShopFlow.Drill;

/// <param name="PerSecond">Visits per second that were finished.</param>
public sealed record Measured(int Replicas, double PerSecond, List<Resource> Resources);

/// <summary>Plays a k6 script, and looks at the other side meanwhile. k6 can say that it is slow, but never why.</summary>
public static class LoadTest
{
    public static string File => Path.Combine(Shell.Root, "out", "measured.json");

    public static async Task RunAsync(string script, string[] settings)
    {
        var shops = await Shop.AddressesAsync();
        await Shop.EmptyAsync();
        var output = Path.Combine(Shell.Root, "out", "k6");
        Directory.CreateDirectory(output);
        foreach (var old in Directory.GetFiles(output)) System.IO.File.Delete(old);

        Console.WriteLine($"{script} {string.Join(' ', settings)} against {shops.Count} x shop ...");
        var before = await Shop.UsageAsync(shops);
        using var stop = new CancellationTokenSource();
        var watching = WatchAsync(stop.Token);
        var clock = Stopwatch.StartNew();
        var (code, log, error) = await Shell.TryAsync("docker", ["compose", "run", "--rm", "--no-deps", .. settings.SelectMany(s => (string[])["-e", s]), "k6", "run", "--quiet", $"/scripts/{script}.js"]);
        var seconds = clock.Elapsed.TotalSeconds;
        stop.Cancel();
        var waiting = await watching;
        var after = await Shop.UsageAsync(shops);

        var summary = Directory.GetFiles(output).SingleOrDefault() ?? throw new InvalidOperationException($"k6 has not run (exit code {code}):\n{log}{error}");
        using var json = JsonDocument.Parse(await System.IO.File.ReadAllTextAsync(summary));
        var k6 = new Summary(json.RootElement);
        Print(k6, code, error);
        if (k6.Visits == 0) return;                                 // freeze.js has requests, but no visits

        List<Resource> resources =
        [
            new("shop CPU", (after.ShopCpu - before.ShopCpu) / k6.Visits, Shop.CpuPerReplica, Scales: true),
            new("PostgreSQL CPU", (after.PostgresCpu - before.PostgresCpu) / k6.Visits, Shop.PostgresCpus, Scales: false),
            new("invoice counter row", (after.CounterHeld - before.CounterHeld) / k6.Visits, 1, Scales: false),
        ];
        Console.WriteLine("\n  Who was busy             per visit    busy, average of the whole test");
        foreach (var r in resources)
            Console.WriteLine($"  {r.Name,-22} {r.Demand * 1000,8:0.00} ms  {100 * Laws.Utilisation(k6.Visits / k6.Seconds, r.Demand, r.Scales ? r.Units * shops.Count : r.Units),4:0} %");
        Console.WriteLine($"\n  PostgreSQL connections: {waiting.Average(w => w.All):0} on average, {waiting.Max(w => w.All)} at most. Waiting for a lock: {waiting.Average(w => w.Locked):0} on average, {waiting.Max(w => w.Locked)} at most");
        await System.IO.File.WriteAllTextAsync(File, JsonSerializer.Serialize(new Measured(shops.Count, k6.Visits / k6.Seconds, resources)));
    }

    private static void Print(Summary k6, int code, string error)
    {
        Console.WriteLine();
        if (k6.Visits > 0)
        {
            Console.WriteLine($"  Visits finished    {k6.Visits,8:0}   ({k6.Visits / k6.Seconds:0.0} per second, {k6["iteration_duration", "avg"] / 1000:0.0} s each)");
            if (k6.BrokenFor is { } rate) Console.WriteLine($"  Broken for those who came at up to {rate} visits per second");
            Console.WriteLine($"  Never sent         {k6["dropped_iterations", "count"],8:0}");
            Console.WriteLine($"  Page, p95          {k6["http_req_duration{name:browse}", "p(95)"],8:0} ms");
            Console.WriteLine($"  Checkout, p95      {k6["http_req_duration{name:checkout}", "p(95)"],8:0} ms");
            Console.WriteLine($"  Orders per second  {k6["orders", "count"] / k6.Seconds,8:0.0}");
        }
        else
        {
            Console.WriteLine($"  Requests           {k6["http_reqs", "count"],8:0}");
            foreach (var p in (string[])["med", "p(95)", "p(99)", "max"]) Console.WriteLine($"  {p,-18} {k6["http_req_duration{name:page}", p],8:0} ms");
        }
        Console.WriteLine($"  Failed             {100 * k6["http_req_failed", "rate"],8:0.0} %");
        Console.WriteLine(code switch { 0 => "  k6 says            all green", 99 => $"  k6 says            broken: {string.Join(", ", k6.Broken)}", _ => $"  k6 says            exit code {code}\n{error}" });
    }

    /// <summary>Asks PostgreSQL every half second what its connections are doing.</summary>
    private static async Task<List<(int All, int Locked)>> WatchAsync(CancellationToken stop)
    {
        var seen = new List<(int, int)>();
        await using var connection = new NpgsqlConnection(Shop.Database);
        await connection.OpenAsync(CancellationToken.None);
        do
        {
            await using var command = new NpgsqlCommand("SELECT count(*)::int, (count(*) FILTER (WHERE wait_event_type = 'Lock'))::int FROM pg_stat_activity WHERE datname = 'shop' AND pid <> pg_backend_pid()", connection);
            await using var row = await command.ExecuteReaderAsync(CancellationToken.None);
            await row.ReadAsync(CancellationToken.None);
            seen.Add((row.GetInt32(0), row.GetInt32(1)));
            try { await Task.Delay(500, stop); } catch (OperationCanceledException) { }
        }
        while (!stop.IsCancellationRequested);
        return seen;
    }

    /// <summary>The file that handleSummary in k6/lib/visit.js writes.</summary>
    private sealed class Summary(JsonElement root)
    {
        private readonly JsonElement _metrics = root.GetProperty("metrics");

        public double Seconds => root.GetProperty("state").GetProperty("testRunDurationMs").GetDouble() / 1000;
        public double Visits => _metrics.TryGetProperty("http_req_duration{name:browse}", out _) ? this["iterations", "count"] : 0;

        /// <summary>From breakpoint.js: the lowest rate whose customers did not get what we have promised.</summary>
        public int? BrokenFor => Broken.Select(b => Regex.Match(b, @"rate:(\d+)")).Where(m => m.Success).Select(m => (int?)int.Parse(m.Groups[1].Value)).Min();

        public double this[string metric, string value] => _metrics.TryGetProperty(metric, out var m) && m.GetProperty("values").TryGetProperty(value, out var v) ? v.GetDouble() : 0;

        public IEnumerable<string> Broken =>
            from metric in _metrics.EnumerateObject()
            where metric.Value.TryGetProperty("thresholds", out _)
            from threshold in metric.Value.GetProperty("thresholds").EnumerateObject()
            where !threshold.Value.GetProperty("ok").GetBoolean()
            select $"{metric.Name} {threshold.Name}";
    }
}
