using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using ShopFlow.Fulfilment;
using ShopFlow.Shop;
using Temporalio.Client;
using Temporalio.Worker;

namespace ShopFlow.Drill;

/// <summary>The shop runs in here (port 5251); the worker is a separate process, so that it can really be killed.</summary>
public sealed class Bench : IAsyncDisposable
{
    public static readonly string Run = DateTime.Now.ToString("HHmmss");
    private readonly WebApplication _shop;
    private Process? _worker;

    private Bench(WebApplication shop, ITemporalClient temporal)
    {
        (_shop, Temporal) = (shop, temporal);
        Books = (Books)shop.Services.GetService(typeof(Books))!;
        Shop = new(new HttpClient { BaseAddress = new("http://localhost:5251") });
    }

    public ITemporalClient Temporal { get; }
    public Books Books { get; }
    public ShopClient Shop { get; }
    public FulfilmentDesk Desk => new(Temporal);
    public FulfilmentDesk DeskOf(string queue) => new(Temporal, queue);

    public static async Task<Bench> OpenAsync()
    {
        var shop = ShopHost.Build([], "http://localhost:5251");
        await shop.StartAsync();
        return new(shop, await TemporalClient.ConnectAsync(new(Setting("Temporal__Address", "localhost:21510")) { Identity = "drill" }));
    }

    public static FulfilmentOrder Order(string kind, int number, int months, FulfilmentPolicy policy) => new($"SO-{Run}-{kind}-{number}", "PHONE", 1, 500m, months, policy);

    /// <summary>Other addresses when this program runs in a container (docker compose run --rm drill price).</summary>
    public static string Setting(string name, string local) => Environment.GetEnvironmentVariable(name) ?? local;

    /// <summary>Starts ShopFlow.Fulfilment, which was built together with this program.</summary>
    public async Task<Process> StartWorkerAsync()
    {
        _worker = Process.Start(new ProcessStartInfo("dotnet", "ShopFlow.Fulfilment.dll") { WorkingDirectory = AppContext.BaseDirectory })!;
        using var http = new HttpClient();
        for (var i = 0; i < 100; i++)
        {
            try { await http.GetStringAsync("http://localhost:5250/health/live"); return _worker; }
            catch (HttpRequestException) when (!_worker.HasExited) { await Task.Delay(100); }
        }
        throw new TimeoutException("The worker did not start");
    }

    public void KillWorker()
    {
        if (_worker is null || _worker.HasExited) return;
        _worker.Kill();
        _worker.WaitForExit();
    }

    /// <summary>A worker inside this program, with one release of the process, until the action ends. That is what a deploy is.</summary>
    public async Task WithReleaseAsync<TWorkflow>(string queue, Func<Task> action)
    {
        using var worker = new TemporalWorker(Temporal, new TemporalWorkerOptions(queue).AddWorkflow<TWorkflow>().AddAllActivities(new FulfilmentActivities(Shop)));
        await worker.ExecuteAsync(action);
    }

    public static void Say(string text) => Console.WriteLine(text);

    public async ValueTask DisposeAsync()
    {
        KillWorker();
        await _shop.DisposeAsync();
    }
}
