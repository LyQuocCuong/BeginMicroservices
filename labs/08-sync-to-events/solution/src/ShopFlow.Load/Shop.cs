using System.Diagnostics;
using System.Net.Http.Json;

namespace ShopFlow.Load;

internal sealed record Stats(long Orders, long Rows, DateTimeOffset? LastAt);

/// <summary>The services as real processes. Stopping one is a kill, not a polite shutdown.</summary>
internal sealed class Shop : IAsyncDisposable
{
    public static readonly IReadOnlyDictionary<string, int> Ports = new Dictionary<string, int>
    {
        ["ordering"] = 5180, ["catalog"] = 5181, ["inventory"] = 5182, ["payment"] = 5183,
        ["notification"] = 5184, ["loyalty"] = 5185, ["fraud"] = 5186, ["analytics"] = 5187,
    };

    private readonly Dictionary<string, Process> _running = [];
    public HttpClient Http { get; } = new(new SocketsHttpHandler { MaxConnectionsPerServer = 256 }) { Timeout = TimeSpan.FromSeconds(10) };
    public string[] Options { get; set; } = [];
    public double DelayScale { get; set; } = 1;

    public async Task StartAsync(CancellationToken ct, params string[] services)
    {
        foreach (var service in services)
        {
            var project = service == "ordering" ? "ShopFlow.Ordering" : "ShopFlow.Services";
            var start = new ProcessStartInfo("dotnet") { UseShellExecute = false };
            foreach (var argument in (string[])[Dll(project), "--role", service, "--urls", $"http://localhost:{Ports[service]}", $"--Lab:ParentPid={Environment.ProcessId}", .. Options])
                start.ArgumentList.Add(argument);
            start.Environment["LAB_DELAY_SCALE"] = DelayScale.ToString(System.Globalization.CultureInfo.InvariantCulture);
            _running.Add(service, Process.Start(start)!);
        }
        foreach (var service in services)
        {
            var clock = Stopwatch.StartNew();
            while (true)
            {
                if (_running[service].HasExited) throw new InvalidOperationException($"{service} stopped at start. Is the port free, and did you run 'docker compose up -d --wait'?");
                try { if (await Http.GetStringAsync(Url(service, "/health"), ct) == service) break; }
                catch (HttpRequestException) when (clock.Elapsed < TimeSpan.FromSeconds(60)) { }
                await Task.Delay(100, ct);
            }
        }
    }

    public async Task KillAsync(string service)
    {
        _running.Remove(service, out var process);
        process!.Kill();
        await process.WaitForExitAsync();
        process.Dispose();
    }

    /// <summary>CPU time the process has used so far: a fair cost figure even on a busy machine.</summary>
    public TimeSpan CpuOf(string service)
    {
        _running[service].Refresh();
        return _running[service].TotalProcessorTime;
    }

    public async Task<Stats> StatsAsync(string service, CancellationToken ct) => (await Http.GetFromJsonAsync<Stats>(Url(service, "/stats"), ct))!;

    /// <summary>Waits until every service has done <paramref name="orders"/> orders.</summary>
    public async Task WaitForAsync(IReadOnlyDictionary<string, long> orders, CancellationToken ct)
    {
        var giveUp = Stopwatch.StartNew();
        foreach (var (service, target) in orders)
            while ((await StatsAsync(service, ct)).Orders < target)
            {
                if (giveUp.Elapsed > TimeSpan.FromMinutes(3)) throw new TimeoutException($"{service} did not catch up");
                await Task.Delay(100, ct);
            }
    }

    public static string Url(string service, string path) => $"http://localhost:{Ports[service]}{path}";

    private static string Dll(string project)
    {
        // .../src/ShopFlow.Load/bin/Release/net10.0 -> .../src/<project>/bin/Release/net10.0
        var here = new DirectoryInfo(AppContext.BaseDirectory);
        return Path.Combine(here.Parent!.Parent!.Parent!.Parent!.FullName, project, "bin", here.Parent.Name, here.Name, $"{project}.dll");
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var service in _running.Keys.ToList()) await KillAsync(service);
        Http.Dispose();
    }
}
