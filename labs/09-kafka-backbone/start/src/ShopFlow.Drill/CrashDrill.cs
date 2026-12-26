using System.Diagnostics;
using ShopFlow.Streaming;

namespace ShopFlow.Drill;

/// <summary>Starts the real analytics process on 9,000 events, kills it three times while it works, then lets it finish.</summary>
public sealed class CrashDrill(Cluster cluster)
{
    public Task RunAsync(CommitMoment commit) => cluster.UsingTopicAsync("drill-crash", 6, async (topic, admin) =>
    {
        Console.WriteLine($"commit {commit}");
        const int events = 9_000;
        cluster.Publish(topic, SampleOrders.Create(events / 3, DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow));

        var folder = Directory.CreateTempSubdirectory("lab09-crash-").FullName;
        var file = Path.Combine(folder, "analytics.db");
        var store = new SalesStore(file);
        var offsets = new GroupOffsets(admin, cluster.Servers);
        Process Start() => Process.Start(new ProcessStartInfo("dotnet",
        [
            Path.Combine(AppContext.BaseDirectory, "ShopFlow.Analytics.dll"), "--urls", "http://localhost:5199",
            "--Feed:BootstrapServers", cluster.Servers, "--Feed:Topic", topic, "--Feed:GroupId", topic, "--Feed:Database", file,
            "--Feed:Commit", commit.ToString(), "--Feed:WorkPerEvent", "00:00:00.0010000",
        ]) { RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = folder })!;

        for (var crash = 1; crash <= 3; crash++)
        {
            var before = store.Report().Events;
            var clock = Stopwatch.StartNew();
            using var victim = Start();
            victim.BeginOutputReadLine();
            victim.BeginErrorReadLine();
            await UntilAsync(victim, () => store.Report().Events > before);
            var first = clock.Elapsed;
            await UntilAsync(victim, () => store.Report().Events > before + 1_000 + crash * 70);
            victim.Kill();
            await victim.WaitForExitAsync();
            Console.WriteLine($"crash {crash}: first new event after {first.TotalSeconds:F1} s, killed at {store.Report().Events:N0} events");
        }

        using (var last = Start())
        {
            last.BeginOutputReadLine();
            last.BeginErrorReadLine();
            try
            {
                while ((await offsets.LagAsync(topic, topic)).Sum(p => p.Lag) > 0) await Task.Delay(200);
                await Task.Delay(1_000);     // the last batch may still be on its way to the store
            }
            finally { last.Kill(); await last.WaitForExitAsync(); }
        }

        var report = store.Report();
        Console.WriteLine($"lag 0   stored {report.Events:N0} of {events:N0}   LOST {events - report.Events:N0}   read twice and ignored {report.Repeats:N0}");
        Directory.Delete(folder, recursive: true);

        static async Task UntilAsync(Process process, Func<bool> condition)
        {
            while (!condition())
            {
                if (process.HasExited) throw new InvalidOperationException("ShopFlow.Analytics did not start. Is port 5199 in use?");
                await Task.Delay(20);
            }
        }
    });
}
