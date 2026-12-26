using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using ShopFlow.Catalog;

namespace ShopFlow.Load;

/// <summary>Three Catalog processes with the settings of one experiment. They share PostgreSQL and Redis, but not their memory.</summary>
public sealed class Replicas : IAsyncDisposable
{
    public const int Products = 1000;
    public static readonly string[] Urls = ["http://localhost:5231", "http://localhost:5232", "http://localhost:5233"];
    private static readonly string Database = Environment.GetEnvironmentVariable("LAB13_DATABASE")
        ?? "Host=localhost;Port=21300;Username=shopflow;Password=shopflow_dev;Database=catalog";
    public static readonly string Redis = Environment.GetEnvironmentVariable("LAB13_REDIS") ?? "localhost:21301";

    private readonly List<Process> _processes = [];

    /// <summary>
    /// HTTP/2: a customer who gives up cancels a stream. With HTTP/1.1 every one of them closes a TCP connection, and a few thousand of those
    /// use up the local ports of the whole machine. Customers decide themselves how long they wait, so no timeout here.
    /// </summary>
    public static HttpClient Browser { get; } = Http2(Timeout.InfiniteTimeSpan);

    private static HttpClient Http2(TimeSpan timeout) => new(new SocketsHttpHandler { EnableMultipleHttp2Connections = true })
    {
        DefaultRequestVersion = HttpVersion.Version20, DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact, Timeout = timeout,
    };

    private static readonly HttpClient Admin = Http2(TimeSpan.FromSeconds(10));

    public static async Task<Replicas> StartAsync(params (string Key, string Value)[] settings)
    {
        await SeedAsync(force: false);
        await FlushRedisAsync();
        var replicas = new Replicas();
        try
        {
            foreach (var url in Urls) replicas.Start(url, settings);
            await Task.WhenAll(Urls.Select(WaitUntilAliveAsync));
            await WarmUpCodeAsync();
            return replicas;
        }
        catch
        {
            await replicas.DisposeAsync();
            throw;
        }
    }

    private void Start(string url, (string Key, string Value)[] settings)
    {
        if (System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(l => l.Port == new Uri(url).Port))
            throw new InvalidOperationException($"Something already listens on {url}. Stop it first.");

        var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        // Its own build output, not the copy next to this tool: that one has no web configuration.
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory.Replace("ShopFlow.Load", "ShopFlow.Catalog"), "ShopFlow.Catalog.dll"));
        start.ArgumentList.Add("--urls");
        start.ArgumentList.Add(url);
        start.Environment["Catalog__Database"] = Database;
        start.Environment["Catalog__Redis"] = Redis;
        start.Environment["Kestrel__EndpointDefaults__Protocols"] = "Http2";
        start.Environment["Logging__LogLevel__Default"] = "None";
        start.Environment["Logging__LogLevel__Microsoft"] = "None";
        foreach (var (key, value) in settings) start.Environment[$"Catalog__{key}"] = value;
        var process = Process.Start(start)!;
        process.OutputDataReceived += (_, _) => { };
        process.ErrorDataReceived += (_, line) => { if (!string.IsNullOrWhiteSpace(line.Data)) Console.Error.WriteLine($"[{url}] {line.Data}"); };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        _processes.Add(process);
    }

    private static async Task WaitUntilAliveAsync(string url)
    {
        for (var i = 0; i < 100; i++)
        {
            try { (await Admin.GetAsync($"{url}/health/live")).Dispose(); return; }
            catch (HttpRequestException) { await Task.Delay(100); }
        }
        throw new InvalidOperationException($"{url} did not start.");
    }

    /// <summary>One counter, summed over the replicas.</summary>
    public static async Task<long> StatAsync(string name) => (await Task.WhenAll(Urls.Select(async url =>
        (await Admin.GetFromJsonAsync<Dictionary<string, long>>($"{url}/stats"))!.GetValueOrDefault(name)))).Sum();

    /// <summary>The first requests of a process are slow (JIT, connections). That is not what we measure, so get it done on products nobody asks for later.</summary>
    private static Task WarmUpCodeAsync() => Parallel.ForEachAsync(Enumerable.Range(0, 180), new ParallelOptions { MaxDegreeOfParallelism = 12 },
        async (i, ct) => (await Browser.GetAsync($"{Urls[i % 3]}/categories/{i % 10}", ct)).Dispose());

    /// <summary>What a warm-up job does before a campaign: read every page once.</summary>
    public static Task WarmAsync(IEnumerable<int> products) => Parallel.ForEachAsync(products, new ParallelOptions { MaxDegreeOfParallelism = 4 },
        async (id, ct) => (await Admin.GetAsync($"{Urls[0]}/products/{id}", ct)).EnsureSuccessStatusCode().Dispose());

    public static async Task SetPriceAsync(string url, int product, decimal price) =>
        (await Admin.PutAsJsonAsync($"{url}/products/{product}/price", new { price })).EnsureSuccessStatusCode();

    public static async Task<decimal> PriceOnPageAsync(string url, int product) =>
        (await Admin.GetFromJsonAsync<ProductPage>($"{url}/products/{product}"))!.Price;

    public static async Task<int> SeedAsync(bool force)
    {
        await using var services = new ServiceCollection().AddLogging().AddCatalog(new CatalogSettings { Database = Database, Level = 0 }).BuildServiceProvider();
        var database = services.GetRequiredService<CatalogDatabase>();
        if (!force && await database.IsSeededAsync(Products)) return 0;
        Console.WriteLine($"Creating {Products} products and the order history...");
        await database.ResetAsync(Products, oldOrders: 200_000);
        return 0;
    }

    private static async Task FlushRedisAsync()
    {
        await using var redis = await StackExchange.Redis.ConnectionMultiplexer.ConnectAsync($"{Redis},allowAdmin=true");
        await redis.GetServers()[0].FlushDatabaseAsync();
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var process in _processes)
        {
            if (!process.HasExited) process.Kill();
            await process.WaitForExitAsync();
            process.Dispose();
        }
    }
}
