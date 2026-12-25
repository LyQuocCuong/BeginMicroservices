using System.Net.Http.Json;

namespace ShopFlow.Load;

public static class Experiments
{
    private const int HomePerSecond = 100, CheckoutPerSecond = 40;
    private const int NormalMs = 100, SlowMs = 5000;

    public static int Usage()
    {
        Console.WriteLine("Experiments: incident [0-6 | save-first-only] | flaky | multiply | metastable | hedge");
        return 1;
    }

    /// <summary>3 s normal, 10 s with a bank that needs 5 s per charge, 5 s normal again.</summary>
    public static async Task<int> IncidentAsync(IEnumerable<int> levels)
    {
        IncidentHeader();
        foreach (var level in levels) await IncidentAsync(Settings.Name(level), Settings.Level(level));
        return 0;
    }

    public static async Task<int> SaveFirstOnlyAsync()
    {
        IncidentHeader();
        await IncidentAsync("0 + save first ONLY", Settings.With(Settings.Unprotected, ("Ordering:HoldConnection", "false")));
        return 0;
    }

    private static void IncidentHeader()
    {
        Console.WriteLine($"{HomePerSecond} home pages/s and {CheckoutPerSecond} checkouts/s. Numbers are for the 10 s in which the bank needs 5 s per charge.");
        Console.WriteLine($"{"",-26} | {"home < 1 s",10} {"p50",8} {"p99",8} | {"checkout ok",11} {"paid",6} {"p50",8} {"p99",8} | {"calls to Payment",16} | home < 1 s after");
    }

    private static async Task IncidentAsync(string name, Dictionary<string, string> settings)
    {
        await using var shop = await Shop.OpenAsync(settings);
        await WarmUpAsync();
        using var close = new CancellationTokenSource();
        var customers = new Customers();
        var arrivals = Task.WhenAll(customers.HomeAsync(HomePerSecond, close.Token), customers.CheckoutAsync(CheckoutPerSecond, close.Token));

        await Task.Delay(TimeSpan.FromSeconds(3));
        var (slowFrom, callsBefore) = (customers.Now, await Shop.StatAsync(Shop.Payment, "requests"));
        await Shop.BankAsync(SlowMs);
        await Task.Delay(TimeSpan.FromSeconds(10));
        var (slowTo, callsAfter) = (customers.Now, await Shop.StatAsync(Shop.Payment, "requests"));
        await Shop.BankAsync(NormalMs);
        await Task.Delay(TimeSpan.FromSeconds(5));
        close.Cancel();
        await arrivals;
        await customers.LastOneOutAsync();

        var (home, checkout) = (customers.Summarize("home", slowFrom, slowTo), customers.Summarize("checkout", slowFrom, slowTo));
        var after = customers.Summarize("home", slowTo, double.MaxValue);
        Console.WriteLine($"{name,-26} | {home.WithinPercent(1000),9:F1}% {Ms(home, .5)} {Ms(home, .99)} | {checkout.OkPercent,10:F1}% {checkout.PaidPercent,5:F1}% {Ms(checkout, .5)} {Ms(checkout, .99)} | {callsAfter - callsBefore,16} | {after.WithinPercent(1000),6:F1}%");
        if (settings["Ordering:AcceptPending"] == "true")
        {
            var pending = await Shop.CountAsync("ordering", "SELECT count(*) FROM orders WHERE status = 'PendingPayment'");
            var waited = System.Diagnostics.Stopwatch.StartNew();
            while (await Shop.CountAsync("ordering", "SELECT count(*) FROM orders WHERE status = 'PendingPayment'") > 0 && waited.Elapsed.TotalSeconds < 60) await Task.Delay(500);
            Console.WriteLine($"{"",-26}   {pending} orders were still 'payment pending' when the load stopped; {await Shop.CountAsync("ordering", "SELECT count(*) FROM orders WHERE status = 'PendingPayment'")} left {waited.Elapsed.TotalSeconds:F0} s later");
        }
    }

    /// <summary>The bank fails 5% of the charges at once. This is what retries are made for.</summary>
    public static async Task<int> FlakyAsync()
    {
        foreach (var (name, level) in new[] { ("no retry", 1), ("3 tries, retry budget 10%", 2) })
        {
            await using var shop = await Shop.OpenAsync(Settings.Level(level));
            await WarmUpAsync();
            await Shop.BankAsync(NormalMs, 0.05);
            var before = await Shop.StatAsync(Shop.Payment, "requests");
            var customers = new Customers();
            await RunForAsync(TimeSpan.FromSeconds(15), stop => customers.CheckoutAsync(CheckoutPerSecond, stop));
            await customers.LastOneOutAsync();
            var all = customers.Summarize("checkout", 0, double.MaxValue);
            Console.WriteLine($"{name,-26} | checkouts {all.Count,4} | failed {all.Count - customers.Visits.Count(v => v.Ok),3} ({100 - all.OkPercent:F2}%) | calls to Payment {await Shop.StatAsync(Shop.Payment, "requests") - before,4}");
        }
        return 0;
    }

    /// <summary>One customer clicks once while the bank answers every charge with an error.</summary>
    public static async Task<int> MultiplyAsync()
    {
        foreach (var (name, settings) in new[] { ("Web, Ordering, Payment: 3 tries each", Settings.ThreeTiersRetry), ("only Ordering: 3 tries", Settings.Level(Settings.LastLevel)) })
        {
            await using var shop = await Shop.OpenAsync(settings);
            await Shop.BankAsync(NormalMs, 1.0);
            var before = await Shop.StatAsync(Shop.Payment, "providerCalls");
            using var response = await Shop.Browser.PostAsJsonAsync("/checkout", new { orderId = Guid.NewGuid(), sku = "PHONE", total = 1_000_000 });
            Console.WriteLine($"{name,-38} | 1 click -> {await Shop.StatAsync(Shop.Payment, "providerCalls") - before,2} calls to the bank | customer sees {(int)response.StatusCode}");
        }
        return 0;
    }

    /// <summary>The bank is slow for 8 seconds, then healthy again. Watch what the shop does AFTER that.</summary>
    public static async Task<int> MetastableAsync()
    {
        await MetastableAsync("Three tiers retry, no deadline, endless waiting line", Settings.ThreeTiersRetry, rescue: true);
        await MetastableAsync("All layers on", Settings.Level(Settings.LastLevel), rescue: false);
        return 0;
    }

    private static async Task MetastableAsync(string name, Dictionary<string, string> settings, bool rescue)
    {
        await using var shop = await Shop.OpenAsync(settings);
        await WarmUpAsync();
        Console.WriteLine($"\n{name}\n{"second",6} | {"clicks",6} | {"good answers",12} | {"calls to Payment",16} | {"waiting line",12} |");
        var customers = new Customers(patienceSeconds: 15);   // stubborn customers: all 27 tries get their chance
        var open = new CancellationTokenSource();
        var arrivals = customers.CheckoutAsync(CheckoutPerSecond, open.Token);

        async Task WatchAsync(int seconds, string whatHappened)
        {
            for (var i = 0; i < seconds; i += 2)
            {
                var (from, before) = (customers.Now, await Shop.StatAsync(Shop.Payment, "requests"));
                await Task.Delay(TimeSpan.FromSeconds(2));
                var (to, after) = (customers.Now, await Shop.StatAsync(Shop.Payment, "requests"));
                Console.WriteLine($"{from,6:F0} | {customers.Clicked(from, to),6} | {customers.AnsweredWell(from, to),12} | {after - before,16} | {await Shop.StatAsync(Shop.Payment, "waiting"),12} | {(i == 0 ? whatHappened : "")}");
            }
        }

        async Task RestartPaymentAsync()
        {
            await shop.StopAsync("Payment");
            await shop.StartAsync("Payment");
        }

        await WatchAsync(4, "normal");
        await Shop.BankAsync(SlowMs);
        await WatchAsync(8, "bank: 5 s per charge");
        await Shop.BankAsync(NormalMs);
        await WatchAsync(14, "bank healthy again, same customers");
        if (rescue)
        {
            await RestartPaymentAsync();
            await WatchAsync(10, "Payment restarted, doors stay open");
            open.Cancel();
            await arrivals;
            await customers.LastOneOutAsync();
            await RestartPaymentAsync();
            open = new CancellationTokenSource();
            arrivals = customers.CheckoutAsync(CheckoutPerSecond, open.Token);
            await WatchAsync(8, "doors closed, everybody out, Payment restarted, doors open");
        }
        open.Cancel();
        await arrivals;
        await customers.LastOneOutAsync();
        var paid = await Shop.PaidOrdersAsync();
        Console.WriteLine($"Charged, although the customer got no good answer: {customers.Visits.Count(v => !v.Ok && paid.Contains(v.OrderId))} of {customers.Visits.Count} orders");
    }

    /// <summary>3% of the order reads hit a tired replica (500 ms).</summary>
    public static async Task<int> HedgeAsync()
    {
        foreach (var hedgeAfter in new[] { 0, 50 })
        {
            await using var shop = await Shop.OpenAsync(Settings.With(Settings.Level(Settings.LastLevel),
                ("Ordering:SlowReadRate", "0.03"), ("Web:HedgeAfterMs", $"{hedgeAfter}")));
            await WarmUpAsync();
            var order = Guid.NewGuid();
            using (await Shop.Browser.PostAsJsonAsync("/checkout", new { orderId = order, sku = "PHONE", total = 1_000_000 })) { }
            var before = await Shop.StatAsync(Shop.Ordering, "reads");
            var customers = new Customers();
            await RunForAsync(TimeSpan.FromSeconds(10), stop => customers.ReadOrderAsync(order, 200, stop));
            await customers.LastOneOutAsync();
            var all = customers.Summarize("order", 0, double.MaxValue);
            Console.WriteLine($"{(hedgeAfter == 0 ? "no hedging" : $"hedge after {hedgeAfter} ms"),-18} | pages {all.Count} ok {all.OkPercent:F1}% | p50 {Ms(all, .5)} p95 {Ms(all, .95)} p99 {Ms(all, .99)} | reads at Ordering {await Shop.StatAsync(Shop.Ordering, "reads") - before}");
        }
        return 0;
    }

    /// <summary>JIT, connection pools: the first requests are always slow and say nothing.</summary>
    private static async Task WarmUpAsync()
    {
        var customers = new Customers();
        await RunForAsync(TimeSpan.FromSeconds(2), stop => Task.WhenAll(customers.HomeAsync(HomePerSecond, stop), customers.CheckoutAsync(20, stop)));
        await customers.LastOneOutAsync();
    }

    private static async Task RunForAsync(TimeSpan time, Func<CancellationToken, Task> load)
    {
        using var stop = new CancellationTokenSource(time);
        await load(stop.Token);
    }

    private static string Ms(Summary summary, double percentile) => $"{summary.Percentile(percentile),5:F0} ms";
}
