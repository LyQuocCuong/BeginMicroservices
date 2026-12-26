using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using ShopFlow.FlashSale;
using ShopFlow.FlashSale.Desks;

namespace ShopFlow.Load;

/// <summary>Customer 1 reaches a process that dies at the worst moment. What do the two databases say, and how long does customer 2 wait?</summary>
public static class Crash
{
    public static async Task<int> RunAsync()
    {
        foreach (var (desk, step) in new[]
        {
            (DeskKind.RowLock, SaleStep.BeforeCommit), (DeskKind.Optimistic, SaleStep.BeforeCommit), (DeskKind.RedisLock, SaleStep.BeforeCommit),
            (DeskKind.RedisTwoSteps, SaleStep.AfterDecrement), (DeskKind.RedisLua, SaleStep.BeforeStore), (DeskKind.RedisLua, SaleStep.BeforeAck),
        }) await OneAsync(desk, step);
        return 0;
    }

    private static async Task OneAsync(DeskKind desk, string step)
    {
        Console.WriteLine($"{desk}, killed at '{step}' (100 phones)");
        await using var back = await Shop.BackOfficeAsync(desk);
        var office = back.GetRequiredService<SaleOffice>();
        await office.OpenAsync(100);
        await using var shop = Shop.Empty();
        await shop.StartOneAsync(Shop.Urls[0], desk, ("KillAt", step));
        // With RedisLua the second replica would take the message before the first one can die with it.
        if (desk != DeskKind.RedisLua) await shop.StartOneAsync(Shop.Urls[1], desk);

        Console.WriteLine($"  customer 1: {await Shop.BuyAsync(Shop.Urls[0], 1)}");
        await shop.DeadAsync(Shop.Urls[0]);
        Show("after the crash", desk, await office.StateAsync());

        if (desk == DeskKind.RedisLua) await shop.StartOneAsync(Shop.Urls[1], desk);
        var clock = Stopwatch.StartNew();
        Console.WriteLine($"  customer 2: {await Shop.BuyAsync(Shop.Urls[1], 2)} after {clock.ElapsedMilliseconds:N0} ms");
        Show("without help", desk, await Shop.QuietAsync(office));
        if (desk == DeskKind.RedisTwoSteps)
        {
            Shop.Print(await back.GetRequiredService<Reconciler>().RunAsync(CancellationToken.None));
            Show("after reconcile", desk, await office.StateAsync());
        }
    }

    private static void Show(string when, DeskKind desk, SaleState state)
    {
        var redis = desk is DeskKind.RedisLua or DeskKind.RedisTwoSteps ? $" | Redis: {state.RedisStock} left, {state.RedisBuyers} buyers, {state.OnTheWay} on the way" : "";
        Console.WriteLine($"  {when,-16} PostgreSQL: {state.Stock} left, {state.Purchases} purchases{redis}");
    }
}
