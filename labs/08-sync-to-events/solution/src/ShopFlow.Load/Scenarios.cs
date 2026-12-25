using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Http.Json;

namespace ShopFlow.Load;

internal static class Scenarios
{
    private static readonly string[] Everyone = ["catalog", "inventory", "payment", "notification", "loyalty", "ordering"];
    private static readonly string[] Subscribers = ["payment", "notification", "loyalty", "fraud", "analytics"];
    private const string Chain = "/checkout-chain", Events = "/checkout";

    public static async Task UpAsync(Shop shop, bool thin, CancellationToken ct)
    {
        if (thin) shop.Options = ["--Lab:ThinEvents=true"];
        await shop.StartAsync(ct, [.. Everyone, "fraud", "analytics"]);
        Console.WriteLine("Ordering http://localhost:5180 · RabbitMQ http://localhost:20873 (shopflow / shopflow_dev) · Ctrl+C stops everything");
        await Task.Delay(Timeout.Infinite, ct);
    }

    /// <summary>All services healthy: what does the customer wait for?</summary>
    public static async Task LatencyAsync(Shop shop, CancellationToken ct)
    {
        await shop.StartAsync(ct, Everyone);
        await WarmUpAsync(shop, ct);
        Console.WriteLine($"{"",-10}{"orders/s",10}{"p50 ms",10}{"p99 ms",10}{"errors",10}");
        foreach (var path in (string[])[Chain, Events, Chain, Events])
        {
            var before = await CountsAsync(shop, ["payment", "notification", "loyalty"], ct);
            var run = await LoadAsync(shop, path, TimeSpan.FromSeconds(8), clients: 16, ct);
            Console.WriteLine($"{path[1..].Replace("checkout-", "").Replace("checkout", "events"),-10}{run.Ok / 8.0,10:F0}{run.P(.5),10:F1}{run.P(.99),10:F1}{run.Failed,10}");
            if (path == Events)
            {
                var loadStopped = DateTimeOffset.UtcNow;
                await shop.WaitForAsync(before.ToDictionary(b => b.Key, b => b.Value + run.Ok), ct);
                foreach (var service in before.Keys)
                    Console.WriteLine($"           {service} had done all of them {Math.Max(0, ((await shop.StatsAsync(service, ct)).LastAt!.Value - loadStopped).TotalSeconds):F1} s after the last checkout");
            }
        }
    }

    /// <summary>Loyalty is killed for 5 seconds.</summary>
    public static async Task OutageAsync(Shop shop, CancellationToken ct)
    {
        await shop.StartAsync(ct, Everyone);
        await WarmUpAsync(shop, ct);

        foreach (var path in (string[])[Chain, Events])
        {
            var paid = (await shop.StatsAsync("payment", ct)).Orders;
            var points = (await shop.StatsAsync("loyalty", ct)).Orders;
            await shop.KillAsync("loyalty");
            var run = await LoadAsync(shop, path, TimeSpan.FromSeconds(5), clients: 16, ct);
            Console.WriteLine($"\n{path[1..]} with Loyalty dead for 5 s: {run.Ok} orders accepted, {run.Failed} customers got an error{(run.Failed > 0 ? $" after waiting {run.MeanWaitForError / 1000:F1} s on average" : "")}");

            var back = Stopwatch.StartNew();
            await shop.StartAsync(ct, "loyalty");
            var started = back.Elapsed;
            if (path == Chain)
                Console.WriteLine($"  cards charged without an order: {(await shop.StatsAsync("payment", ct)).Orders - paid - run.Ok}");
            else
            {
                await shop.WaitForAsync(new Dictionary<string, long> { ["loyalty"] = points + run.Ok }, ct);
                var stats = await shop.StatsAsync("loyalty", ct);
                Console.WriteLine($"  Loyalty is back after {started.TotalSeconds:F1} s and has caught up {(back.Elapsed - started).TotalSeconds:F1} s later: missing {points + run.Ok - stats.Orders}, counted twice {stats.Rows - stats.Orders}");
            }
        }
    }

    /// <summary>Every service answers 1% of its HTTP calls with an error. Formula against reality.</summary>
    public static async Task AvailabilityAsync(Shop shop, CancellationToken ct)
    {
        const double failure = 0.01;
        (shop.DelayScale, shop.Options) = (0, [$"--Lab:FailureRate={failure.ToString(System.Globalization.CultureInfo.InvariantCulture)}"]);
        await shop.StartAsync(ct, Everyone);
        await WarmUpAsync(shop, ct);
        foreach (var (path, calls) in (IEnumerable<(string, int)>)[(Chain, 5), (Events, 1)])
        {
            var run = await LoadAsync(shop, path, count: 10_000, clients: 16, ct, lines: 1);   // one product = one call to Catalog
            Console.WriteLine($"{path[1..],-16} {calls} call(s) in a row: computed {100 * Math.Pow(1 - failure, calls):F2}%, measured {100.0 * run.Ok / (run.Ok + run.Failed):F2}% of {run.Ok + run.Failed} checkouts");
        }
        Console.WriteLine("\nThe same formula for 99.9% per service, 30 days:");
        foreach (var calls in (int[])[1, 5, 10])
            Console.WriteLine($"  {calls,2} in a row: {100 * Math.Pow(0.999, calls):F2}%  = {(1 - Math.Pow(0.999, calls)) * 30 * 24 * 60:F0} minutes of failing checkouts");
    }

    /// <summary>Five subscribers come back to a queue with 3,000 orders. What does that cost Ordering? Thin event against fat event.</summary>
    public static async Task ThinAsync(Shop shop, CancellationToken ct)
    {
        const int backlog = 3_000;
        shop.DelayScale = 0;
        foreach (var thin in (bool[])[true, false])
        {
            shop.Options = [$"--Lab:ThinEvents={thin}"];
            await shop.StartAsync(ct, ["catalog", "inventory", "ordering", .. Subscribers]);
            await WarmUpAsync(shop, ct, chain: false);
            var counts = await CountsAsync(shop, Subscribers, ct);
            foreach (var service in Subscribers) await shop.KillAsync(service);

            await LoadAsync(shop, Events, count: backlog, clients: 16, ct);
            var (reads, cpu, clock) = (await ReadsAsync(shop, ct), shop.CpuOf("ordering"), Stopwatch.StartNew());
            await shop.StartAsync(ct, Subscribers);
            await shop.WaitForAsync(counts.ToDictionary(c => c.Key, c => c.Value + backlog), ct);
            var seconds = clock.Elapsed.TotalSeconds;
            await SettledAsync(shop, "payment", ct);
            var callbacks = await ReadsAsync(shop, ct) - reads;

            Console.WriteLine($"{(thin ? "thin" : "fat"),-5}{backlog} orders in the queues, {Subscribers.Length} subscribers come back: {callbacks} calls to Ordering ({(double)callbacks / backlog:F1} per order), "
                + $"Ordering used {(shop.CpuOf("ordering") - cpu).TotalSeconds:F1} s of CPU; queues empty after {seconds:F1} s");
            foreach (var service in (string[])["catalog", "inventory", "ordering", .. Subscribers]) await shop.KillAsync(service);
        }
    }

    private sealed record Run(int Ok, int Failed, double[] Sorted, double MeanWaitForError)
    {
        public double P(double p) => Sorted.Length == 0 ? 0 : Sorted[Math.Min(Sorted.Length - 1, (int)(p * Sorted.Length))];
    }

    private static Task<Run> LoadAsync(Shop shop, string path, TimeSpan duration, int clients, CancellationToken ct)
    {
        var clock = Stopwatch.StartNew();
        return LoadAsync(shop, path, () => clock.Elapsed < duration, clients, ct);
    }

    private static Task<Run> LoadAsync(Shop shop, string path, int count, int clients, CancellationToken ct, int lines = 2)
    {
        var left = count;
        return LoadAsync(shop, path, () => Interlocked.Decrement(ref left) >= 0, clients, ct, lines);
    }

    /// <summary>Each client waits for its answer before it orders again (closed loop). A slow shop therefore gets fewer orders.</summary>
    private static async Task<Run> LoadAsync(Shop shop, string path, Func<bool> goOn, int clients, CancellationToken ct, int lines = 2)
    {
        var (times, errors) = (new ConcurrentBag<double>(), new ConcurrentBag<double>());
        await Task.WhenAll(Enumerable.Range(0, clients).Select(_ => Task.Run(async () =>
        {
            while (goOn())
            {
                var start = Stopwatch.GetTimestamp();
                var ok = await CheckoutAsync(shop, path, lines, ct);
                (ok ? times : errors).Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            }
        }, ct)));
        return new Run(times.Count, errors.Count, [.. times.Order()], errors.IsEmpty ? 0 : errors.Average());
    }

    private static async Task<bool> CheckoutAsync(Shop shop, string path, int lines, CancellationToken ct)
    {
        var order = new
        {
            orderId = Guid.NewGuid(), customerId = $"C-{Random.Shared.Next(1, 5000)}",
            lines = Enumerable.Range(0, lines).Select(i => new { sku = $"SKU-{Random.Shared.Next(1, 100) + 100 * i:D3}", quantity = 1 }).ToArray(),
        };
        try { using var response = await shop.Http.PostAsJsonAsync(Shop.Url("ordering", path), order, ct); return response.IsSuccessStatusCode; }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested) { return false; }
    }

    /// <summary>JIT, connection pools and Wolverine's generated handlers.</summary>
    private static async Task WarmUpAsync(Shop shop, CancellationToken ct, bool chain = true)
    {
        for (var i = 0; i < 100; i++)
        {
            await CheckoutAsync(shop, Events, 2, ct);
            if (chain && i < 20) await CheckoutAsync(shop, Chain, 2, ct);
        }
        await SettledAsync(shop, "payment", ct);
    }

    private static async Task<Dictionary<string, long>> CountsAsync(Shop shop, string[] services, CancellationToken ct)
    {
        var counts = new Dictionary<string, long>();
        foreach (var service in services) counts[service] = await SettledAsync(shop, service, ct);
        return counts;
    }

    /// <summary>The count once it has stopped moving for a second.</summary>
    private static async Task<long> SettledAsync(Shop shop, string service, CancellationToken ct)
    {
        for (long last = -1; ;)
        {
            var now = (await shop.StatsAsync(service, ct)).Orders;
            if (now == last) return now;
            last = now;
            await Task.Delay(1000, ct);
        }
    }

    private static async Task<long> ReadsAsync(Shop shop, CancellationToken ct) =>
        (await shop.Http.GetFromJsonAsync<Dictionary<string, long>>(Shop.Url("ordering", "/stats"), ct))!["orderReads"];
}
