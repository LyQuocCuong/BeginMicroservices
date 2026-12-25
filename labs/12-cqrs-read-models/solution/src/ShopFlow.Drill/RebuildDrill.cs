using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using ShopFlow.ReadModels;

namespace ShopFlow.Drill;

/// <summary>
/// Builds v2 while customers order and support searches, swaps, goes back. OrderHistory must run with v1 (port 5221); the consumer of v2 runs in here.
/// </summary>
public sealed class RebuildDrill(ReadModelSet models, string history)
{
    private int _reads, _errors, _orders;
    private double _slowest;

    public async Task RunAsync(bool keep)
    {
        if (await models.Switch.LiveAsync() != "v1") { Console.WriteLine("v1 must be live and up to date. Start OrderHistory first."); return; }
        await models.DropAsync("v2");
        using var stop = new CancellationTokenSource();
        var traffic = Task.WhenAll(OrdersAsync(stop.Token), ReadsAsync("customers/C-00001/orders", stop.Token), ReadsAsync("support/search?q=0900000001", stop.Token));
        await ShowAsync("start");

        // 1. A second consumer group reads the topic from the first event.
        using var admin = models.KafkaAdmin();
        var events = await models.LagAsync(admin, "v2");
        var clock = Stopwatch.StartNew();
        using var feed = new OrderFeed(models, "v2", NullLogger.Instance);
        await feed.StartAsync(CancellationToken.None);
        while (await models.LagAsync(admin, "v2") > 100) await Task.Delay(100);
        Console.WriteLine($"v2 built: {events:N0} events in {clock.Elapsed.TotalSeconds:F1} s = {events / clock.Elapsed.TotalSeconds:N0} per second, while new orders kept coming");

        // 2. Compare document by document, 3. swap, 4. go back.
        foreach (var to in new[] { "v2", "v1" })
        {
            clock.Restart();
            var comparison = await models.Switch.SwitchAsync(to);
            Drills.Print(comparison);
            Console.WriteLine($"  compare + switch {clock.Elapsed.TotalSeconds:F1} s");
            await ShowAsync(to == "v2" ? "after the switch" : "after the way back");
            if (!comparison.Same) break;
        }
        if (keep) Console.WriteLine("v2 stays. Start OrderHistory with --ReadModel:Generation=v2 to keep it up to date, then: switch --to v2");

        stop.Cancel();
        await traffic;
        await feed.StopAsync(CancellationToken.None);
        if (!keep) await models.DropAsync("v2");
        Console.WriteLine($"meanwhile: {_orders:N0} new orders, {_reads:N0} page views, {_errors} errors, slowest page {_slowest:F0} ms");
    }

    private async Task ShowAsync(string moment)
    {
        using var http = new HttpClient();
        var plain = (await http.GetFromJsonAsync<JsonElement>($"{history}/support/search?q=nguyen%20thi%20anh")).GetArrayLength();
        Console.WriteLine($"  {moment}: live = {await models.Switch.LiveAsync()}, search \"nguyen thi anh\" finds {plain} orders");
    }

    private async Task OrdersAsync(CancellationToken ct)
    {
        var id = $"{DateTime.UtcNow:HHmmss}";
        var keys = await models.Vault.GetOrCreateKeysAsync([.. Enumerable.Range(1, 50).Select(n => SampleOrders.Customer(n).Id)], CancellationToken.None);
        using var publisher = new OrderPublisher(models.Options.BootstrapServers, models.Options.Topic);
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(20));
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                var (n, now) = (++_orders, DateTimeOffset.UtcNow);
                var customer = SampleOrders.Customer(n % 50 + 1);
                var order = new SampleOrder($"SO-{id}-{n:D5}", customer.Id, [new OrderLine("SKU-0001", "Product 1", 1, 55_000m)], now, now, "card", now, "GHN", $"GHN-{id}-{n}");
                foreach (var e in order.ToEvents(customer, keys[customer.Id])) await publisher.PublishAsync(e, CancellationToken.None);
            }
        }
        catch (OperationCanceledException) { }
    }

    private async Task ReadsAsync(string path, CancellationToken ct)
    {
        using var http = new HttpClient();
        while (!ct.IsCancellationRequested)
        {
            var started = Stopwatch.GetTimestamp();
            try { await http.GetStringAsync($"{history}/{path}", CancellationToken.None); }
            catch (HttpRequestException) { Interlocked.Increment(ref _errors); }
            Interlocked.Increment(ref _reads);
            _slowest = Math.Max(_slowest, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
    }
}
