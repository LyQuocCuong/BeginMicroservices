using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using ShopFlow.FlashSale;

namespace ShopFlow.Load;

/// <summary>Two real processes of the shop. A C# "lock" would protect neither from the other.</summary>
public sealed class Shop : IAsyncDisposable
{
    public static readonly string[] Urls = ["http://localhost:5240", "http://localhost:5241"];
    public static readonly string Database = Environment.GetEnvironmentVariable("LAB14_DATABASE")
        ?? "Host=localhost;Port=21400;Username=shopflow;Password=shopflow_dev;Database=inventory;Timeout=5";
    public static readonly string Redis = Environment.GetEnvironmentVariable("LAB14_REDIS") ?? "localhost:21401";
    private static readonly string PassKey = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    /// <summary>
    /// HTTP/2: 10,000 customers share a few hundred connections. With HTTP/1.1 every waiting customer needs a TCP port of this machine.
    /// Customers decide themselves how long they wait, so no timeout here.
    /// </summary>
    public static HttpClient Browser { get; } = new(new SocketsHttpHandler { EnableMultipleHttp2Connections = true })
    {
        DefaultRequestVersion = HttpVersion.Version20, DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact, Timeout = Timeout.InfiniteTimeSpan,
    };

    private readonly Dictionary<string, Process> _processes = [];

    public static async Task<Shop> StartAsync(DeskKind desk, params (string Key, string Value)[] settings)
    {
        var shop = new Shop();
        try
        {
            await Task.WhenAll(Urls.Select(url => shop.StartOneAsync(url, desk, settings)));
            return shop;
        }
        catch { await shop.DisposeAsync(); throw; }
    }

    public static Shop Empty() => new();

    public async Task StartOneAsync(string url, DeskKind desk, params (string Key, string Value)[] settings)
    {
        if (IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(l => l.Port == new Uri(url).Port))
            throw new InvalidOperationException($"Something already listens on {url}. Stop it first.");

        var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        // Its own build output, not the copy next to this tool: that one has no web configuration.
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory.Replace("ShopFlow.Load", "ShopFlow.FlashSale"), "ShopFlow.FlashSale.dll"));
        start.ArgumentList.Add("--urls");
        start.ArgumentList.Add(url);
        start.Environment["Sale__Database"] = $"{Database};Maximum Pool Size=40;Application Name=shop";
        start.Environment["Sale__Redis"] = Redis;
        start.Environment["Sale__Desk"] = desk.ToString();
        start.Environment["Sale__PassKey"] = PassKey;
        start.Environment["Kestrel__EndpointDefaults__Protocols"] = "Http2";
        start.Environment["Logging__LogLevel__Default"] = "None";
        start.Environment["Logging__LogLevel__Microsoft"] = "None";
        foreach (var (key, value) in settings) start.Environment[$"Sale__{key}"] = value;
        var process = Process.Start(start)!;
        process.OutputDataReceived += (_, _) => { };
        process.ErrorDataReceived += (_, line) => { if (!string.IsNullOrWhiteSpace(line.Data)) Console.Error.WriteLine($"[{url}] {line.Data}"); };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        lock (_processes) _processes[url] = process;

        for (var i = 0; i < 150; i++)
        {
            try { (await Browser.GetAsync($"{url}/health/live")).Dispose(); return; }
            catch (HttpRequestException) { await Task.Delay(100); }
        }
        throw new InvalidOperationException($"{url} did not start.");
    }

    /// <summary>Waits until this process is really gone.</summary>
    public Task DeadAsync(string url) => _processes[url].WaitForExitAsync();

    /// <summary>The answer of the shop, or "GaveUp" / "NoAnswer".</summary>
    public static async Task<string> BuyAsync(string url, long customer, string? pass = null, double patienceSeconds = 10)
    {
        using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(patienceSeconds));
        try
        {
            using var response = await Browser.PostAsJsonAsync($"{url}/sale/buy", new { customerId = customer, pass }, patience.Token);
            return (await response.Content.ReadFromJsonAsync<JsonElement>(patience.Token)).GetProperty("outcome").GetString()!;
        }
        catch (OperationCanceledException) { return "GaveUp"; }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException) { return "NoAnswer"; }
    }

    /// <summary>The first requests of a process are slow (JIT, connections). That is not what we measure.</summary>
    public async Task WarmUpAsync(SaleOffice office, bool room = false)
    {
        await office.OpenAsync(40);
        await Parallel.ForEachAsync(Enumerable.Range(1, 600), new ParallelOptions { MaxDegreeOfParallelism = 32 }, async (i, ct) =>
        {
            var url = Urls[i % 2];
            var place = room ? await Browser.GetFromJsonAsync<QueuePlace>($"{url}/sale/queue/{-i}", ct) : null;
            await BuyAsync(url, -i, place?.Pass);
            (await Browser.GetAsync($"{url}/products/{i}", ct)).Dispose();
        });
        await QuietAsync(office);
    }

    /// <summary>Waits until no purchase is on its way to PostgreSQL any more.</summary>
    public static async Task<SaleState> QuietAsync(SaleOffice office)
    {
        for (var i = 0; ; i++)
        {
            var state = await office.StateAsync();
            if (state.OnTheWay == 0 || i == 200) return state;
            await Task.Delay(100);
        }
    }

    /// <summary>Attempts that were thrown away, summed over the replicas.</summary>
    public static async Task<(long Conflicts, long LockAttempts)> WasteAsync()
    {
        var states = await Task.WhenAll(Urls.Select(url => Browser.GetFromJsonAsync<SaleState>($"{url}/sale/status")));
        return (states.Sum(s => s!.Conflicts), states.Sum(s => s!.LockAttempts));
    }

    /// <summary>The classes of the shop, used directly by this tool to open a sale and to read the result.</summary>
    public static async Task<ServiceProvider> BackOfficeAsync(DeskKind desk)
    {
        var services = new ServiceCollection().AddLogging()
            .AddSale(new SaleSettings { Database = $"{Database};Maximum Pool Size=4;Application Name=office", Redis = Redis, Desk = desk }).BuildServiceProvider();
        await services.GetRequiredService<SaleDatabase>().CreateAsync();
        return services;
    }

    public static async Task<int> OpenByHandAsync(int phones)
    {
        await using var back = await BackOfficeAsync(DeskKind.RedisLua);
        await back.GetRequiredService<SaleOffice>().OpenAsync(phones);
        Console.WriteLine($"The sale is open: {phones} phones.");
        return 0;
    }

    public static async Task<int> ReconcileByHandAsync()
    {
        await using var back = await BackOfficeAsync(DeskKind.RedisLua);
        Print(await back.GetRequiredService<Reconciler>().RunAsync(CancellationToken.None));
        return 0;
    }

    public static void Print(ReconcileReport report) => Console.WriteLine(
        $"  reconcile: stored late {report.StoredLate}, forgotten by Redis {report.ForgottenByRedis}, overpromised {report.Overpromised.Length}, "
        + $"Redis stock {report.RedisStockBefore?.ToString() ?? "(none)"} -> {report.StockAfter}");

    public async ValueTask DisposeAsync()
    {
        foreach (var process in _processes.Values)
        {
            if (!process.HasExited) process.Kill();
            await process.WaitForExitAsync();
            process.Dispose();
        }
    }
}
