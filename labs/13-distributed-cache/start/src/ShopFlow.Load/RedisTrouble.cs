using System.Diagnostics;

namespace ShopFlow.Load;

/// <summary>Redis dies, or answers one second late, for 10 seconds in the middle of the rush.</summary>
public static class RedisTrouble
{
    private const int PagesPerSecond = 900, OrdersPerSecond = 20, Ttl = 20, From = 4, To = 14, End = 20, ProxyPort = 5239;

    public static async Task<int> RunAsync(string kind, int[] levels)
    {
        Console.WriteLine($"{Replicas.Products} products, {PagesPerSecond} pages + {OrdersPerSecond} orders per second. Redis is {kind} from second {From} to {To}. Numbers of those 10 seconds:");
        Console.WriteLine($"{"level",-20}{"peak q/s",10}{"page ok %",11}{"503 %",8}{"gave up %",11}{"p50 ms",10}{"p99 ms",10}{"order ok %",12}{"order p99",11}{"| after: ok %",15}");
        foreach (var level in levels)
        {
            await using var proxy = new SlowProxy(ProxyPort, Replicas.Redis);
            await using var replicas = await Replicas.StartAsync(
                ("Level", $"{level}"), ("Ttl", TimeSpan.FromSeconds(Ttl).ToString()), ("Redis", kind == "slow" ? proxy.Address : Replicas.Redis));
            await Replicas.WarmAsync(Enumerable.Range(1, Replicas.Products));

            var customers = new Customers();
            await Task.WhenAll(
                customers.LookAsync(Replicas.Products, PagesPerSecond, End),
                customers.BuyAsync(OrdersPerSecond, End),
                customers.WatchQueriesAsync(End),
                TroubleAsync(customers, kind, proxy));
            await customers.LastOneOutAsync();

            var pages = customers.Summarize("page", From, To);
            var orders = customers.Summarize("checkout", From, To);
            Console.WriteLine($"{Noon.Name(level),-20}{customers.Queries(From, To).Peak,10:N0}{pages.Percent(200),11:N1}{pages.Percent(503),8:N1}{pages.Percent(0),11:N1}{pages.Percentile(.5),10:N1}{pages.Percentile(.99),10:N1}"
                + $"{orders.Percent(201),12:N1}{orders.Percentile(.99),11:N1}{customers.Summarize("page", To, End).Percent(200),15:N1}");
        }
        return 0;
    }

    private static async Task TroubleAsync(Customers customers, string kind, SlowProxy proxy)
    {
        await Task.Delay(TimeSpan.FromSeconds(From - customers.Now));
        if (kind == "slow") proxy.Delay = TimeSpan.FromSeconds(1); else await DockerAsync("kill");
        await Task.Delay(TimeSpan.FromSeconds(Math.Max(0, To - customers.Now)));
        if (kind == "slow") proxy.Delay = TimeSpan.Zero; else await DockerAsync("start");
    }

    /// <summary>Only the container of this lab.</summary>
    private static async Task DockerAsync(string action)
    {
        using var docker = Process.Start(new ProcessStartInfo("docker", [action, "sf13-redis"]) { RedirectStandardOutput = true })!;
        await docker.WaitForExitAsync();
        if (docker.ExitCode != 0) throw new InvalidOperationException($"docker {action} sf13-redis failed.");
    }
}
