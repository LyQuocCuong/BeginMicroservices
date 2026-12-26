using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using ShopFlow.FlashSale;
using ShopFlow.FlashSale.Handover;
using StackExchange.Redis;

namespace ShopFlow.Load;

/// <summary>A bigger sale, so that there is something to lose: 3,000 phones, 1,000 clicks per second. Redis is killed after 2 seconds and comes back.</summary>
public static class RedisRestart
{
    private const int Phones = 3000, ClickCount = 12_000, Seconds = 12;

    public static async Task<int> RunAsync()
    {
        try
        {
            Console.WriteLine($"{Phones:N0} phones, {ClickCount:N0} clicks in {Seconds} s. 'docker kill sf14-redis' at second 2, 'docker start' right after.");
            await OneAsync("no AOF, a script reloads the full stock", "no", "everysec", reload: true);
            await OneAsync("no AOF, reconcile", "no", "everysec", reload: false);
            await OneAsync("AOF everysec, reconcile", "yes", "everysec", reload: false);
            await OneAsync("AOF always, reconcile", "yes", "always", reload: false);
        }
        finally { await ComposeUpAsync("yes", "everysec"); }
        return 0;
    }

    private static async Task OneAsync(string name, string aof, string fsync, bool reload)
    {
        await ComposeUpAsync(aof, fsync);
        await using var back = await Shop.BackOfficeAsync(DeskKind.RedisLua);
        var office = back.GetRequiredService<SaleOffice>();
        await using var shop = await Shop.StartAsync(DeskKind.RedisLua);
        await shop.WarmUpAsync(office);
        await office.OpenAsync(Phones);

        var crowd = new Crowd();
        var clicking = crowd.ClickAsync(ClickCount, Seconds);
        await Task.Delay(2000);
        await DockerAsync("kill", "sf14-redis");
        await DockerAsync("start", "sf14-redis");
        var cache = back.GetRequiredService<IConnectionMultiplexer>().GetDatabase();
        await AnswersAsync(cache);
        var afterRestart = await office.StateAsync();
        ReconcileReport? report = null;
        if (reload)
        {
            await back.GetRequiredService<OrderHandover>().EnsureGroupAsync();
            await cache.StringSetAsync(back.GetRequiredService<SaleKeys>().Stock, Phones);
        }
        else report = await back.GetRequiredService<Reconciler>().RunAsync(CancellationToken.None);
        var openAgain = crowd.Now;
        await clicking;
        var state = await Shop.QuietAsync(office);

        var stored = (await back.GetRequiredService<SaleDatabase>().BuyersAsync(CancellationToken.None)).ToHashSet();
        var told = crowd.Clicks.Where(c => c.Outcome is "Reserved" or "AlreadyBought").Select(c => c.Customer).ToHashSet();
        var before = crowd.Clicks.Where(c => c.Second < 2 && c.Outcome == "Reserved").Select(c => c.Milliseconds).ToArray();
        Console.WriteLine($"{name}");
        Console.WriteLine($"  Redis after the restart: stock {afterRestart.RedisStock?.ToString() ?? "(none)"}, {afterRestart.RedisBuyers} buyers; PostgreSQL: {afterRestart.Purchases} purchases; selling again at {openAgain:N1} s");
        if (report is not null) Shop.Print(report);
        Console.WriteLine($"  sold {state.Purchases:N0} of {Phones:N0}, oversold {state.Oversold}, told 'yes' but no purchase: {told.Except(stored).Count()}, purchase without a 'yes': {stored.Except(told).Count()}"
            + $" | before the kill: p50 {Crowd.Percentile(before, .5):N1} ms, p99 {Crowd.Percentile(before, .99):N1} ms");
    }

    private static async Task AnswersAsync(IDatabase cache)
    {
        for (var i = 0; ; i++)
        {
            try { await cache.PingAsync(); return; }
            catch (Exception ex) when (i < 100 && ex is (RedisException or TimeoutException)) { await Task.Delay(100); }
        }
    }

    /// <summary>Only the Redis of this lab, recreated with other persistence settings.</summary>
    private static async Task ComposeUpAsync(string aof, string fsync)
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "docker-compose.yml")))
            folder = folder.Parent ?? throw new InvalidOperationException("docker-compose.yml not found above " + AppContext.BaseDirectory);
        var start = new ProcessStartInfo("docker", ["compose", "-f", Path.Combine(folder.FullName, "docker-compose.yml"), "up", "-d", "--wait", "redis"]);
        start.Environment["SF14_APPENDONLY"] = aof;
        start.Environment["SF14_APPENDFSYNC"] = fsync;
        await RunAsync(start);
    }

    private static Task DockerAsync(params string[] arguments) => RunAsync(new ProcessStartInfo("docker", arguments));

    private static async Task RunAsync(ProcessStartInfo start)
    {
        start.RedirectStandardOutput = start.RedirectStandardError = true;
        using var docker = Process.Start(start)!;
        var (output, errors) = (docker.StandardOutput.ReadToEndAsync(), docker.StandardError.ReadToEndAsync());
        await docker.WaitForExitAsync();
        if (docker.ExitCode != 0) throw new InvalidOperationException($"docker {string.Join(' ', start.ArgumentList)}: {await errors} {await output}");
    }
}
