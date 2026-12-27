using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace ShopFlow.Drill;

/// <summary>Starts one release, sends customers, and shows what everybody can see from outside. The inside is your job.</summary>
public static class Day
{
    private const string Shop = "http://localhost:5330";
    private const int Afternoon = 30, Evening = 120, EveningStarts = 20, Cores = 2, MegabytesOfHeap = 200;
    private static readonly HttpClient Http = new(new SocketsHttpHandler { MaxConnectionsPerServer = 10_000 }) { Timeout = TimeSpan.FromSeconds(10) };

    public static async Task RunAsync(string release, int? seconds)
    {
        using var stop = seconds is { } s ? new CancellationTokenSource(TimeSpan.FromSeconds(s)) : new();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
        await using var reviews = await ReviewsAsync();
        using var shop = await StartAsync(release);
        Console.WriteLine($"Release \"{release}\" is running with {Cores} CPUs and {MegabytesOfHeap} MB of heap. Process id: {shop.Id}\n\n  time   pages/s      p50      p99   failed     CPU     RAM");

        var answers = new ConcurrentQueue<(double Milliseconds, bool Ok)>();
        var clock = Stopwatch.StartNew();
        var customers = CustomersAsync(answers, clock, stop.Token);
        var cpu = shop.TotalProcessorTime;
        while (!stop.IsCancellationRequested)
        {
            try { await Task.Delay(5000, stop.Token); } catch (OperationCanceledException) { }
            shop.Refresh();
            if (shop.HasExited) { Console.WriteLine($"  {clock.Elapsed.TotalSeconds,3:0}s   the process is gone, exit code {shop.ExitCode}"); stop.Cancel(); break; }
            Print(clock.Elapsed, answers, (shop.TotalProcessorTime - cpu).TotalSeconds / 5 / Cores, shop.WorkingSet64);
            cpu = shop.TotalProcessorTime;
        }
        await customers;
        if (!shop.HasExited) shop.Kill();
        await shop.WaitForExitAsync();
    }

    private static void Print(TimeSpan time, ConcurrentQueue<(double Milliseconds, bool Ok)> answers, double cpu, long memory)
    {
        var last = new List<(double Milliseconds, bool Ok)>();
        while (answers.TryDequeue(out var a)) last.Add(a);
        var sorted = last.Select(a => a.Milliseconds).Order().ToArray();
        string At(double p) => sorted.Length == 0 ? "-" : $"{sorted[(int)Math.Min(sorted.Length - 1, sorted.Length * p)]:0} ms";
        Console.WriteLine($"  {time.TotalSeconds,3:0}s  {last.Count / 5.0,7:0}  {At(0.5),8} {At(0.99),8}  {(last.Count == 0 ? 0 : 100.0 * last.Count(a => !a.Ok) / last.Count),5:0.0} %  {100 * cpu,4:0} %  {memory / 1e6,4:0} MB");
    }

    /// <summary>Open model (Lab 22): customers come, whether the shop is fast or not.</summary>
    private static async Task CustomersAsync(ConcurrentQueue<(double, bool)> answers, Stopwatch clock, CancellationToken stop)
    {
        var sent = 0;
        double due = 0, last = 0;
        while (!stop.IsCancellationRequested)
        {
            var now = clock.Elapsed.TotalSeconds;
            due += (now - last) * (now < EveningStarts ? Afternoon : Evening);
            last = now;
            for (; sent < due; sent++) _ = OneAsync();
            await Task.Delay(10, CancellationToken.None);
        }

        async Task OneAsync()
        {
            var started = Stopwatch.GetTimestamp();
            var ok = false;
            try { using var answer = await Http.GetAsync($"{Shop}/products/{Random.Shared.Next(1, 1001)}", stop); ok = answer.IsSuccessStatusCode; }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException) { }
            answers.Enqueue((Stopwatch.GetElapsedTime(started).TotalMilliseconds, ok));
        }
    }

    /// <summary>Another team's service. It always needs 200 ms, and it does so for any number of callers.</summary>
    private static async Task<WebApplication> ReviewsAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://localhost:5339");
        var reviews = builder.Build();
        reviews.MapGet("/reviews/{id:int}/average", async (int id) => { await Task.Delay(200); return Results.Text($"{1 + id % 5}"); });
        await reviews.StartAsync();
        return reviews;
    }

    private static async Task<Process> StartAsync(string release)
    {
        if (await IsUpAsync()) throw new InvalidOperationException("Port 5330 is taken. Is another drill still running?");
        var folder = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, $"../../../../ShopFlow.Shop/bin/{new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name}/net10.0"));
        var start = new ProcessStartInfo("dotnet", "ShopFlow.Shop.dll") { WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var (name, value) in new Dictionary<string, string>
        {
            ["ASPNETCORE_URLS"] = Shop, ["RELEASE"] = release,
            ["FEED_PER_SECOND"] = "20000",                                         // hours of price changes in one minute
            ["DOTNET_PROCESSOR_COUNT"] = $"{Cores}",                                 // as in a small container
            ["DOTNET_GCHeapHardLimit"] = $"{MegabytesOfHeap * 1024L * 1024:X}",     // hexadecimal, that is how .NET wants it
        }) start.Environment[name] = value;
        // Where dotnet-monitor listens (README, step 5). `nosuspend`: start at once, also when nobody is there.
        start.Environment["DOTNET_DiagnosticPorts"] = OperatingSystem.IsWindows() ? "shopflow-lab23,nosuspend" : "/tmp/shopflow-lab23.sock,nosuspend";

        var shop = Process.Start(start)!;
        shop.OutputDataReceived += (_, _) => { };                                  // read and dropped: a full pipe would stop the service
        shop.ErrorDataReceived += (_, e) => { if (e.Data is { Length: > 0 } line && !line.StartsWith("   ")) Console.WriteLine($"  shop: {line}"); };
        shop.BeginOutputReadLine();
        shop.BeginErrorReadLine();
        if (OperatingSystem.IsWindows() || OperatingSystem.IsLinux()) shop.ProcessorAffinity = (1 << Cores) - 1;
        for (var waited = Stopwatch.StartNew(); !await IsUpAsync(); await Task.Delay(200))
            if (shop.HasExited || waited.Elapsed > TimeSpan.FromSeconds(30))
            {
                if (!shop.HasExited) shop.Kill();
                throw new InvalidOperationException("The shop did not start. Is \"docker compose up -d\" running?");
            }
        return shop;
    }

    private static async Task<bool> IsUpAsync()
    {
        try { return (await Http.GetAsync($"{Shop}/health")).IsSuccessStatusCode; }
        catch (HttpRequestException) { return false; }
    }
}
