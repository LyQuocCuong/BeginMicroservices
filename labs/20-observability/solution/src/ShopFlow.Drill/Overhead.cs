using System.Diagnostics;

namespace ShopFlow.Drill;

/// <summary>
/// The same steady work with and without telemetry, by turns, so that a busy moment of this computer does not hit only one side.
/// We count the CPU time of our own processes: the time per order would also measure how much the Collector and the stores steal here.
/// </summary>
public static class Overhead
{
    private const int Orders = 600, PerSecond = 60;

    public static async Task MeasureAsync(int rounds)
    {
        Console.WriteLine($"{Orders} orders per round, {PerSecond} per second\n");
        Console.WriteLine($"{"telemetry",-10} {"ordering",12} {"inventory",12} {"payment",12}   CPU per order");
        for (var round = 1; round <= rounds; round++)
            foreach (var off in round % 2 == 1 ? new[] { true, false } : [false, true])
            {
                await using var shop = await Shop.OpenAsync($"--OTEL_SDK_DISABLED={off.ToString().ToLowerInvariant()}");
                await Shop.TrafficAsync(200, PerSecond);                       // warm-up
                var before = shop.CpuTimes();
                await Shop.TrafficAsync(Orders, PerSecond);
                await Task.Delay(1000);
                var used = shop.CpuTimes().Zip(before, (now, was) => (now - was).TotalMilliseconds / Orders).ToList();
                Console.WriteLine($"{(off ? "off" : "on"),-10} {used[2],9:0.00} ms {used[0],9:0.00} ms {used[1],9:0.00} ms");
            }
    }
}
