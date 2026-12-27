using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace ShopFlow.Drill;

/// <summary>The real way of an alert: Ordering -> Prometheus -> Alertmanager -> the phone, which is played by this program.</summary>
public static class PagerDrill
{
    private const string Ordering = "http://localhost:5310";
    private const string Burning = "CheckoutBurnsBudget";

    public static async Task RunAsync()
    {
        var rings = new List<(DateTime At, string Text)>();
        await using var phone = await PhoneAsync(rings);
        await ForgetEarlierDrillsAsync();
        using var ordering = await StartOrderingAsync();
        using var stop = new CancellationTokenSource();
        var traffic = TrafficAsync(10, stop.Token);
        try
        {
            Console.WriteLine("The shop is open, 10 checkouts per second. Waiting until Prometheus knows it and is calm ...");
            await UntilAsync(async () => await Lab.ValueAsync("slo:sli_bad:ratio_rate5m{slo=\"checkout\"}") == 0 && (await PagesAsync()).Count == 0,
                TimeSpan.FromMinutes(3), "Prometheus does not see a healthy checkout. See http://localhost:22190/alerts");
            await Task.Delay(TimeSpan.FromSeconds(20));
            lock (rings) rings.Clear();

            Console.WriteLine("Now every checkout fails.");
            await FaultsAsync(new { failPercent = 100 });
            var broken = DateTime.UtcNow;
            await UntilAsync(async () => (await PagesAsync()).Contains(Burning), TimeSpan.FromMinutes(3), "No alert after 3 minutes.");
            Console.WriteLine($"  {(DateTime.UtcNow - broken).TotalSeconds,4:0} s  the alert fires in Prometheus");
            await UntilAsync(() => { lock (rings) return Task.FromResult(rings.Any(r => r.Text.Contains($"{Burning} firing"))); }, TimeSpan.FromMinutes(2), "The phone did not ring. See http://localhost:22193");
            lock (rings) foreach (var (at, text) in rings) Console.WriteLine($"  {(at - broken).TotalSeconds,4:0} s  {text}");
        }
        finally { stop.Cancel(); await traffic; ordering.Kill(); await ordering.WaitForExitAsync(); }
    }

    public static async Task SteadyAsync()
    {
        using var stop = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
        await using var phone = await PhoneAsync([], print: true);
        using var ordering = await StartOrderingAsync();
        Console.WriteLine("10 checkouts per second, and this window is the phone. Stop with Ctrl+C.\nBreak something: Invoke-RestMethod http://localhost:5310/faults -Method Put -ContentType application/json -Body '{\"failPercent\": 100}'");
        await TrafficAsync(10, stop.Token);
        ordering.Kill();
        await ordering.WaitForExitAsync();
    }

    /// <summary>
    /// A drill wants a normal day, and three things remember the last one: the 6-hour window, Alertmanager (it says the same thing only
    /// once in 4 hours), and Prometheus (it repeats for 15 minutes that the old alert is over, and a new one would join that old group).
    /// </summary>
    private static async Task ForgetEarlierDrillsAsync()
    {
        using (var delete = await Lab.Http.PostAsync($"{Lab.Prometheus}/api/v1/admin/tsdb/delete_series?match[]={Uri.EscapeDataString("{job=\"ordering\"}")}&match[]={Uri.EscapeDataString("{__name__=~\"slo:.+\"}")}", null)) delete.EnsureSuccessStatusCode();
        await Lab.DockerAsync("compose", "restart", "prometheus", "alertmanager");
        await UntilAsync(async () =>
        {
            try { return (await Lab.Http.GetAsync($"{Lab.Prometheus}/-/ready")).IsSuccessStatusCode; }
            catch (HttpRequestException) { return false; }
        }, TimeSpan.FromMinutes(1), "Prometheus does not come back. See: docker compose logs prometheus");
    }

    private static async Task<WebApplication> PhoneAsync(List<(DateTime, string)> rings, bool print = false)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://localhost:5319");
        var phone = builder.Build();
        phone.MapPost("/{receiver}", async (string receiver, HttpRequest request) =>
        {
            var message = await request.ReadFromJsonAsync<JsonElement>();
            var alerts = message.GetProperty("alerts").EnumerateArray().Select(a => $"{a.GetProperty("labels").GetProperty("alertname")} {a.GetProperty("status")}").Distinct();
            var text = $"{(receiver == "pager" ? "the phone rings" : receiver)}: {string.Join(", ", alerts)}";
            if (receiver != "heartbeat") lock (rings) rings.Add((DateTime.UtcNow, text));
            if (print) Console.WriteLine($"  {DateTime.Now:HH:mm:ss}  {text}");
        });
        await phone.StartAsync();
        return phone;
    }

    private static async Task<Process> StartOrderingAsync()
    {
        if (await IsUpAsync()) throw new InvalidOperationException("Port 5310 is taken. Stop your own ShopFlow.Ordering first, the drill starts one itself.");
        var folder = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, $"../../../../ShopFlow.Ordering/bin/{new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name}/net10.0"));
        var process = Process.Start(new ProcessStartInfo("dotnet", "ShopFlow.Ordering.dll") { WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false })!;
        process.OutputDataReceived += (_, _) => { };              // read and dropped: a full pipe would stop the service
        process.ErrorDataReceived += (_, _) => { };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        for (var waited = Stopwatch.StartNew(); !await IsUpAsync(); await Task.Delay(200))
            if (process.HasExited || waited.Elapsed > TimeSpan.FromSeconds(30))
            {
                if (!process.HasExited) process.Kill();
                throw new InvalidOperationException("Ordering did not start. Is \"docker compose up -d\" running? Try: dotnet run --project src/ShopFlow.Ordering");
            }
        return process;
    }

    private static async Task TrafficAsync(int perSecond, CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1.0 / perSecond));
        while (!stop.IsCancellationRequested)
        {
            _ = CheckoutAsync();
            await timer.WaitForNextTickAsync(CancellationToken.None);
        }

        static async Task CheckoutAsync()
        {
            try { (await Lab.Http.PostAsJsonAsync($"{Ordering}/checkout", new { sku = "TEA-01", quantity = 1 })).Dispose(); }
            catch (HttpRequestException) { }
        }
    }

    /// <summary>
    /// The pages that are firing right now. The series ALERTS would be the wrong place to ask: after a restart of Prometheus
    /// a query still finds its last sample for 5 minutes, also when the alert is long over.
    /// </summary>
    private static async Task<List<string>> PagesAsync() =>
        [.. (await Lab.Http.GetFromJsonAsync<JsonElement>($"{Lab.Prometheus}/api/v1/alerts")).GetProperty("data").GetProperty("alerts").EnumerateArray()
            .Where(a => a.GetProperty("state").GetString() == "firing" && a.GetProperty("labels").TryGetProperty("severity", out var severity) && severity.GetString() == "page")
            .Select(a => a.GetProperty("labels").GetProperty("alertname").GetString()!)];

    private static async Task FaultsAsync(object setting) => (await Lab.Http.PutAsJsonAsync($"{Ordering}/faults", setting)).EnsureSuccessStatusCode();

    private static async Task<bool> IsUpAsync()
    {
        try { return (await Lab.Http.GetAsync($"{Ordering}/health")).IsSuccessStatusCode; }
        catch (HttpRequestException) { return false; }
    }

    private static async Task UntilAsync(Func<Task<bool>> reached, TimeSpan patience, string otherwise)
    {
        for (var waited = Stopwatch.StartNew(); !await reached(); await Task.Delay(250))
            if (waited.Elapsed > patience) throw new InvalidOperationException(otherwise);
    }
}
