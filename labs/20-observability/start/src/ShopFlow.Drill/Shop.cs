using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;

namespace ShopFlow.Drill;

/// <summary>The three services as processes of their own. They end with the drill.</summary>
public sealed class Shop : IAsyncDisposable
{
    public const string Ordering = "http://localhost:5300";
    private static readonly HttpClient Http = new(new SocketsHttpHandler { MaxConnectionsPerServer = 200 }) { Timeout = TimeSpan.FromSeconds(20) };
    private readonly List<Process> _services = [];

    /// <param name="settings">Extra settings for all services, for example "--Payment:SkipUnknownAnswers=true".</param>
    public static async Task<Shop> OpenAsync(params string[] settings)
    {
        if (await IsUpAsync()) throw new InvalidOperationException("Port 5300 is taken. Stop your own ShopFlow.Ordering first, the drill starts one itself.");
        var shop = new Shop();
        foreach (var name in new[] { "Inventory", "Payment", "Ordering" }) shop._services.Add(Start(name, settings));
        for (var waited = Stopwatch.StartNew(); !await IsUpAsync() || !await IsUpAsync("http://localhost:5302"); await Task.Delay(200))
            if (waited.Elapsed > TimeSpan.FromSeconds(40) || shop._services.Any(s => s.HasExited))
            {
                await shop.DisposeAsync();
                throw new InvalidOperationException("The services did not start. Is \"docker compose up -d\" running? Try: dotnet run --project src/ShopFlow.Ordering");
            }
        // What an earlier drill left behind is not waiting any more.
        await using (var database = Npgsql.NpgsqlDataSource.Create("Host=localhost;Port=22054;Username=postgres;Password=demo"))
        await using (var close = database.CreateCommand("update orders set status = 'Abandoned' where status = 'Pending'"))
            await close.ExecuteNonQueryAsync();
        // Open means: one order went all the way. The consumers need a moment until they have their partitions.
        var first = (await OrderAsync("card"))!;
        for (var tries = 0; await StatusAsync(first) == "Pending" && tries < 200; tries++) await Task.Delay(100);
        return shop;
    }

    public static async Task<string?> OrderAsync(string paymentMethod, string customer = "C-1042")
    {
        using var response = await Http.PostAsJsonAsync($"{Ordering}/orders", new { customerId = customer, email = "an.nguyen@example.com", sku = "TEA-01", quantity = 1, paymentMethod });
        return response.IsSuccessStatusCode ? (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString() : null;
    }

    public static async Task<string> StatusAsync(string order) =>
        (await Http.GetFromJsonAsync<JsonElement>($"{Ordering}/orders/{order}")).GetProperty("status").GetString()!;

    /// <summary>Orders at a steady pace. One of 20 pays with a wallet. If wanted, one of 50 with a gift card, which always fails.</summary>
    public static async Task<List<(string Id, string Method)>> TrafficAsync(int orders, double perSecond, bool giftCards = false, CancellationToken ct = default)
    {
        var (clock, placing) = (Stopwatch.StartNew(), new List<Task<(string?, string)>>());
        for (var n = 1; n <= orders && !ct.IsCancellationRequested; n++)
        {
            var method = giftCards && n % 50 == 0 ? "gift-card" : n % 20 == 0 ? "wallet" : "card";
            placing.Add(PlaceAsync(method));
            var wait = TimeSpan.FromSeconds(n / perSecond) - clock.Elapsed;
            if (wait > TimeSpan.Zero) await Task.Delay(wait, ct).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
        return [.. (await Task.WhenAll(placing)).Where(o => o.Item1 is not null).Select(o => (o.Item1!, o.Item2))];

        static async Task<(string?, string)> PlaceAsync(string method) => (await OrderAsync(method), method);
    }

    /// <summary>In the order Inventory, Payment, Ordering.</summary>
    public List<TimeSpan> CpuTimes() => [.. _services.Select(s => { s.Refresh(); return s.TotalProcessorTime; })];

    private static Process Start(string name, string[] settings)
    {
        var folder = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, $"../../../../ShopFlow.{name}/bin/{Path.GetFileName(Path.GetDirectoryName(AppContext.BaseDirectory.TrimEnd('/', '\\')))}/net10.0"));
        var start = new ProcessStartInfo("dotnet") { WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        start.ArgumentList.Add($"ShopFlow.{name}.dll");
        foreach (var setting in settings) start.ArgumentList.Add(setting);
        var process = Process.Start(start)!;
        process.OutputDataReceived += (_, _) => { };      // read and dropped: a full pipe would stop the service
        process.ErrorDataReceived += (_, _) => { };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return process;
    }

    private static async Task<bool> IsUpAsync(string url = Ordering)
    {
        try { return (await Http.GetAsync($"{url}/health")).IsSuccessStatusCode; }
        catch (HttpRequestException) { return false; }
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var service in _services)
        {
            if (!service.HasExited) service.Kill(entireProcessTree: true);
            await service.WaitForExitAsync();
            service.Dispose();
        }
    }
}
