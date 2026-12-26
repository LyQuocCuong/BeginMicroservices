using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using ShopFlow.FlashSale;
using ShopFlow.FlashSale.Desks;

namespace ShopFlow.Load;

/// <summary>ONE phone. Customer 1 gets the lock, then the process stops for 4 seconds. The lease is 1 second.</summary>
public static class Pause
{
    public static async Task<int> RunAsync()
    {
        foreach (var fencing in new[] { false, true })
        {
            Console.WriteLine($"One phone, lease 1 s, the first holder stops for 4 s, fencing {(fencing ? "ON" : "OFF")}");
            await using var back = await Shop.BackOfficeAsync(DeskKind.RedisLock);
            var office = back.GetRequiredService<SaleOffice>();
            await office.OpenAsync(1);
            await using var shop = Shop.Empty();
            (string, string)[] settings = [("Lease", "00:00:01"), ("Fencing", $"{fencing}")];
            await Task.WhenAll(
                shop.StartOneAsync(Shop.Urls[0], DeskKind.RedisLock, [.. settings, ("PauseAt", SaleStep.BeforeWrite), ("PauseFor", "00:00:04")]),
                shop.StartOneAsync(Shop.Urls[1], DeskKind.RedisLock, settings));

            var clock = Stopwatch.StartNew();
            async Task CustomerAsync(int number, string url) => Console.WriteLine($"  customer {number}: {await Shop.BuyAsync(url, number)} at {clock.Elapsed.TotalSeconds:N1} s");
            var first = CustomerAsync(1, Shop.Urls[0]);
            await Task.Delay(500);   // customer 1 is holding the lock now, and asleep
            await Task.WhenAll(first, CustomerAsync(2, Shop.Urls[1]));

            var state = await office.StateAsync();
            Console.WriteLine($"  PostgreSQL: {state.Purchases} purchases for 1 phone, stock says {state.Stock}");
        }
        return 0;
    }
}
