using System.Diagnostics;
using System.Text.Json;

namespace ShopFlow.GameDay;

/// <summary>Everything that kubectl does for the game day.</summary>
public static class Cluster
{
    /// <summary>Chaos Mesh says it in the status of the experiment: did it find a target, and did it break it?</summary>
    public static async Task<bool> StartAsync(string file, TimeSpan patience)
    {
        await KubectlAsync("apply", "-f", file);
        for (var watch = Stopwatch.StartNew(); watch.Elapsed < patience; await Task.Delay(200))
            if (IsInjected(await KubectlAsync("get", "-f", file, "-o", "json"))) return true;
        return false;
    }

    public static bool IsInjected(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("status", out var status) || !status.TryGetProperty("conditions", out var conditions)) return false;
        bool Is(string type) => conditions.EnumerateArray().Any(c => c.GetProperty("type").GetString() == type && c.GetProperty("status").GetString() == "True");
        return Is("Selected") && Is("AllInjected");
    }

    /// <summary>Comes back when Chaos Mesh has repaired what it broke.</summary>
    public static Task StopAsync(string file) => KubectlAsync("delete", "-f", file, "--ignore-not-found", "--timeout=40s");

    public static async Task<HashSet<string>> AskAsync(string database, string sql) =>
        [.. (await KubectlAsync("exec", "-n", "shop", $"deployment/{database}", "--", "psql", "-U", "shop", "-Atc", sql)).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];

    private static async Task<string> KubectlAsync(params string[] arguments)
    {
        using var process = Process.Start(new ProcessStartInfo("kubectl", arguments) { RedirectStandardOutput = true, RedirectStandardError = true })!;
        var (output, error) = (process.StandardOutput.ReadToEndAsync(), process.StandardError.ReadToEndAsync());
        await process.WaitForExitAsync();
        return process.ExitCode == 0 ? await output : throw new InvalidOperationException($"kubectl {string.Join(' ', arguments)}: {await error}");
    }
}

/// <summary>Money and orders have to agree, whatever happened. This is asked of the databases, not of the services.</summary>
public sealed record Books(IReadOnlySet<string> Paid, IReadOnlySet<string> Pending, IReadOnlySet<string> Charged)
{
    public int ChargedWithoutOrder => Charged.Count(id => !Paid.Contains(id) && !Pending.Contains(id));
    public int PaidWithoutCharge => Paid.Count(id => !Charged.Contains(id));
    public int NotCollectedYet => Pending.Count(id => !Charged.Contains(id));

    public static async Task<Books> OpenAsync() => new(
        await Cluster.AskAsync("orders-db", "SELECT id FROM orders WHERE status = 'paid'"),
        await Cluster.AskAsync("orders-db", "SELECT id FROM orders WHERE status = 'pending'"),
        await Cluster.AskAsync("payments-db", "SELECT order_id FROM charges"));
}
