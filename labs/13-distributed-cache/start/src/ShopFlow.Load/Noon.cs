namespace ShopFlow.Load;

/// <summary>The incident: pages stored at the same moment expire at the same moment, in the middle of the rush.</summary>
public static class Noon
{
    private const int PerSecond = 2000, Ttl = 10, OpenShopAt = 6, Seconds = 10;

    public static string Name(int level) => level switch
    {
        0 => "0 no cache", 1 => "1 cache-aside", 2 => "2 + jitter", 3 => "3 HybridCache", 4 => "4 + Redis guard", 5 => "5 + database gate", _ => "6 + stale pages",
    };

    public static async Task<int> RunAsync(int products, int[] levels)
    {
        Console.WriteLine($"{products} product(s) cached at once for {Ttl} s; {PerSecond} visits per second for {Seconds} s, around the moment they expire. 3 replicas.");
        Console.WriteLine($"{"level",-20}{"page queries",14}{"peak q/s",10}{"p50 ms",10}{"p99 ms",10}{"max ms",10}{"ok %",8}");
        foreach (var level in levels)
        {
            await using var replicas = await Replicas.StartAsync(("Level", $"{level}"), ("Ttl", TimeSpan.FromSeconds(Ttl).ToString()));
            await Replicas.WarmAsync(Enumerable.Range(1, products));
            if (level > 0) await Task.Delay(TimeSpan.FromSeconds(OpenShopAt));

            var customers = new Customers();
            await Task.WhenAll(customers.LookAsync(products, PerSecond, Seconds), customers.WatchQueriesAsync(Seconds + 0.5));
            await customers.LastOneOutAsync();
            var (total, peak) = customers.Queries(0, Seconds + 1);
            var pages = customers.Summarize("page", 0, Seconds);
            Console.WriteLine($"{Name(level),-20}{total,14:N0}{peak,10:N0}{pages.Percentile(.5),10:N1}{pages.Percentile(.99),10:N1}{pages.Percentile(1),10:N1}{pages.Percent(200),8:N1}");
        }
        return 0;
    }
}
