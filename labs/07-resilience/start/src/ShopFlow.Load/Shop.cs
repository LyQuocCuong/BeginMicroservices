using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using Npgsql;

namespace ShopFlow.Load;

/// <summary>Web, Ordering and Payment as three processes, started with the settings of one experiment and stopped at the end.</summary>
public sealed class Shop : IAsyncDisposable
{
    public const string Web = "http://localhost:5170", Ordering = "http://localhost:5171", Payment = "http://localhost:5172";
    private static readonly string Server =
        Environment.GetEnvironmentVariable("LAB07_SERVER") ?? "Host=localhost;Port=20700;Username=shopflow;Password=shopflow_dev";

    private readonly Dictionary<string, string> _settings;
    private readonly Dictionary<string, Process> _processes = [];

    private Shop(Dictionary<string, string> settings) => _settings = settings;

    /// <summary>Enough connections and patience for an open-loop load: this side must never be the bottleneck.</summary>
    public static HttpClient Browser { get; } = new(new SocketsHttpHandler { PooledConnectionLifetime = Timeout.InfiniteTimeSpan })
    {
        BaseAddress = new(Web), Timeout = Timeout.InfiniteTimeSpan,   // Customers decide how long they wait
    };

    private static readonly HttpClient Admin = new() { Timeout = TimeSpan.FromSeconds(10) };

    public static async Task<Shop> OpenAsync(Dictionary<string, string> settings)
    {
        var shop = new Shop(settings);
        try
        {
            await shop.StartAsync("Payment");
            await shop.StartAsync("Ordering");
            // Before the worker in Ordering wakes up and finishes the pending orders of the previous experiment.
            await ExecuteAsync("ordering", "TRUNCATE orders");
            await ExecuteAsync("payment", "TRUNCATE payments");
            await shop.StartAsync("Web");
            return shop;
        }
        catch
        {
            await shop.DisposeAsync();
            throw;
        }
    }

    public async Task StartAsync(string service)
    {
        var url = service switch { "Web" => Web, "Ordering" => Ordering, _ => Payment };
        if (await IsAliveAsync(url)) throw new InvalidOperationException($"Something already answers on {url}. Stop it first.");

        // .../src/ShopFlow.Load/bin/Release/net10.0/  →  .../src/ShopFlow.Web/bin/Release/net10.0/ShopFlow.Web.dll
        var dll = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory.Replace("ShopFlow.Load", $"ShopFlow.{service}"), $"ShopFlow.{service}.dll"));
        var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        start.ArgumentList.Add(dll);
        foreach (var (key, value) in _settings) start.Environment[key.Replace(":", "__")] = value;
        start.Environment["Logging__LogLevel__Default"] = "None";
        var process = Process.Start(start)!;
        process.OutputDataReceived += (_, _) => { };
        process.ErrorDataReceived += (_, line) => { if (!string.IsNullOrWhiteSpace(line.Data)) Console.Error.WriteLine($"[{service}] {line.Data}"); };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        _processes[service] = process;

        for (var i = 0; i < 100; i++)
        {
            if (await IsAliveAsync(url)) return;
            if (process.HasExited) break;
            await Task.Delay(100);
        }
        throw new InvalidOperationException($"{service} did not start. Is PostgreSQL running? docker compose up -d --wait");
    }

    public async Task StopAsync(string service)
    {
        if (!_processes.Remove(service, out var process)) return;
        if (!process.HasExited) process.Kill();
        await process.WaitForExitAsync();
        process.Dispose();
    }

    public static async Task BankAsync(int delayMs, double failureRate = 0) =>
        (await Admin.PutAsJsonAsync($"{Payment}/simulator", new { delayMs, failureRate })).EnsureSuccessStatusCode();

    /// <summary>A counter of a service, or -1 when it does not answer.</summary>
    public static async Task<long> StatAsync(string service, string name)
    {
        try
        {
            return (await Admin.GetFromJsonAsync<JsonElement>($"{service}/stats")).GetProperty(name).GetInt64();
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            return -1;
        }
    }

    public static async Task<long> CountAsync(string database, string sql)
    {
        await using var db = NpgsqlDataSource.Create($"{Server};Database={database};Pooling=false");
        await using var command = db.CreateCommand(sql);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    public static async Task<HashSet<Guid>> PaidOrdersAsync()
    {
        await using var db = NpgsqlDataSource.Create($"{Server};Database=payment;Pooling=false");
        await using var command = db.CreateCommand("SELECT order_id FROM payments");
        await using var reader = await command.ExecuteReaderAsync();
        var ids = new HashSet<Guid>();
        while (await reader.ReadAsync()) ids.Add(reader.GetGuid(0));
        return ids;
    }

    private static async Task ExecuteAsync(string database, string sql)
    {
        await using var db = NpgsqlDataSource.Create($"{Server};Database={database};Pooling=false");
        await using var command = db.CreateCommand(sql);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<bool> IsAliveAsync(string url)
    {
        try
        {
            using var response = await Admin.GetAsync($"{url}/health/live");
            return true;
        }
        catch (HttpRequestException)
        {
            return false;
        }
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var service in _processes.Keys.ToList()) await StopAsync(service);
    }
}
