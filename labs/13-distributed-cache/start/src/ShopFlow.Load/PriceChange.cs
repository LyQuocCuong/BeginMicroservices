namespace ShopFlow.Load;

/// <summary>The price changes on replica 1. How long do replicas 2 and 3 show the old one?</summary>
public static class PriceChange
{
    private const int Product = 42, LocalTtl = 3, Ttl = 20;

    public static async Task<int> RunAsync()
    {
        Console.WriteLine($"Memory of a replica: {LocalTtl} s. Redis: {Ttl} s (+/- 20%). The change goes to replica 1; replicas 2 and 3 are asked every 10 ms.");
        Console.WriteLine($"{"variant",-52}{"replica 1",12}{"replica 2",12}{"replica 3",12}{"changes",9}   longest time with the old price, ms");
        await RowAsync("tag only, replica 1 is read again", level: 3, broadcast: false, readFirst: true, changes: 3);
        await RowAsync("tag only, nobody reads on replica 1", level: 3, broadcast: false, readFirst: false, changes: 1);
        await RowAsync("tag + message to all replicas", level: 3, broadcast: true, readFirst: true, changes: 50);
        await RowAsync("level 6 (stale pages), message lost", level: 6, broadcast: false, readFirst: false, changes: 1);
        await RowAsync("level 6 (stale pages) + message", level: 6, broadcast: true, readFirst: true, changes: 50);
        return 0;
    }

    private static async Task RowAsync(string name, int level, bool broadcast, bool readFirst, int changes)
    {
        await using var replicas = await Replicas.StartAsync(("Level", $"{level}"), ("Broadcast", $"{broadcast}"),
            ("Ttl", TimeSpan.FromSeconds(Ttl).ToString()), ("LocalTtl", TimeSpan.FromSeconds(LocalTtl).ToString()));
        var price = 0m;
        foreach (var url in Replicas.Urls) price = await Replicas.PriceOnPageAsync(url, Product);

        var longest = new double[3];
        for (var change = 0; change < changes; change++)
        {
            await Replicas.SetPriceAsync(Replicas.Urls[0], Product, ++price);
            var changed = System.Diagnostics.Stopwatch.StartNew();
            await Task.WhenAll(Enumerable.Range(readFirst ? 0 : 1, readFirst ? 3 : 2).Select(async i =>
                longest[i] = Math.Max(longest[i], await OldPriceAsync(Replicas.Urls[i], price, changed))));
        }
        Console.WriteLine($"{name,-52}{(readFirst ? $"{longest[0]:N0}" : "-"),12}{longest[1],12:N0}{longest[2],12:N0}{changes,9}");
    }

    private static async Task<double> OldPriceAsync(string url, decimal price, System.Diagnostics.Stopwatch changed)
    {
        while (await Replicas.PriceOnPageAsync(url, Product) != price)
        {
            if (changed.Elapsed.TotalSeconds > 60) throw new TimeoutException($"{url} never showed the new price.");
            await Task.Delay(10);
        }
        return changed.Elapsed.TotalMilliseconds;
    }
}
