using System.Net.Http.Json;
using Npgsql;

namespace ShopFlow.Drill;

/// <summary>What everybody together has used so far. Two of these, before and after, give the use of one load test.</summary>
public sealed record Usage(double ShopCpu, double PostgresCpu, double CounterHeld);

public static class Shop
{
    public const double CpuPerReplica = 0.5, PostgresCpus = 1;                 // the same as in docker-compose.yml
    public const string Database = "Host=localhost;Port=22254;Database=shop;Username=postgres;Password=postgres;Pooling=false";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    public static async Task UpAsync(int replicas)
    {
        Console.WriteLine("Building the shop ...");
        await Shell.RunAsync("docker", "compose", "stop", "shop");             // a running replica keeps the old files open
        await Shell.RunAsync("dotnet", "publish", "src/ShopFlow.Shop", "-c", "Release", "-o", "out/shop", "-v", "quiet");
        await Shell.RunAsync("docker", "compose", "up", "-d", "--scale", $"shop={replicas}", "shop");

        var addresses = await AddressesAsync();
        await Task.WhenAll(addresses.Select(WarmUpAsync));
        Console.WriteLine($"{addresses.Count} x shop with {CpuPerReplica} CPU, 1 x PostgreSQL with {PostgresCpus} CPU. Ready.");
    }

    public static async Task<List<string>> AddressesAsync()
    {
        var ports = (await Shell.RunAsync("docker", "compose", "ps", "shop", "--format", "{{range .Publishers}}{{.PublishedPort}} {{end}}")).Split((char[])[' ', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries);
        var addresses = ports.Where(p => p != "0").Distinct().Order().Select(p => $"http://localhost:{p}").ToList();
        return addresses.Count > 0 ? addresses : throw new InvalidOperationException("The shop is closed. First: dotnet run --project src/ShopFlow.Drill -- up 1");
    }

    /// <summary>The first requests pay for the JIT compiler. They would make every visit look more expensive than it is.</summary>
    private static async Task WarmUpAsync(string address)
    {
        for (var tries = 0; !await IsUpAsync(address); tries++, await Task.Delay(250))
            if (tries > 120) throw new InvalidOperationException($"{address} does not answer. See: docker compose logs shop");
        await Parallel.ForAsync(1, 1500, new ParallelOptions { MaxDegreeOfParallelism = 4 }, async (i, ct) =>
        {
            (await Http.GetAsync($"{address}/products{(i % 3 == 0 ? "?page=" : "/")}{i % 200 + 1}", ct)).EnsureSuccessStatusCode();
            if (i % 10 == 0) (await Http.PostAsJsonAsync($"{address}/cart", new { visit = Guid.NewGuid(), productId = 1 }, ct)).EnsureSuccessStatusCode();
        });
        for (var i = 0; i < 3; i++) (await Http.PostAsJsonAsync($"{address}/checkout", new { productId = 1 })).EnsureSuccessStatusCode();
        await Task.Delay(TimeSpan.FromSeconds(2));                              // the compiler works on in the background
    }

    private static async Task<bool> IsUpAsync(string address)
    {
        try { return (await Http.GetAsync($"{address}/admin/health")).IsSuccessStatusCode; }
        catch (HttpRequestException) { return false; }
    }

    public static async Task<Usage> UsageAsync(IEnumerable<string> addresses)
    {
        var shops = await Task.WhenAll(addresses.Select(a => Http.GetFromJsonAsync<Counters>($"{a}/admin/counters")));
        var cgroup = await Shell.RunAsync("docker", "compose", "exec", "-T", "postgres", "cat", "/sys/fs/cgroup/cpu.stat");
        return new(shops.Sum(s => s!.CpuSeconds), double.Parse(cgroup.Split('\n')[0].Split(' ')[1]) / 1e6, shops.Sum(s => s!.CounterHeldSeconds));
    }

    /// <summary>Every test starts with the same database: no orders, and no old carts.</summary>
    public static async Task EmptyAsync()
    {
        await using var db = NpgsqlDataSource.Create(Database);
        foreach (var sql in (string[])["TRUNCATE orders, cart_lines", "UPDATE invoice_counter SET last = 0"])
        {
            await using var command = db.CreateCommand(sql);
            await command.ExecuteNonQueryAsync();
        }
    }

    private sealed record Counters(double CpuSeconds, double CounterHeldSeconds, long CounterHeldTimes);
}
