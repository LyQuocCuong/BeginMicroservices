using Microsoft.Extensions.DependencyInjection;
using ShopFlow.FlashSale;

namespace ShopFlow.Load;

/// <summary>100 phones, 10,000 clicks within 2 seconds.</summary>
public static class Rush
{
    private const int Phones = 100, ClickCount = 10_000, PagesPerSecond = 100;
    private const double ClickSeconds = 2, Before = 2;

    public static async Task<int> RunAsync(DeskKind[] desks)
    {
        Header();
        foreach (var desk in desks) await OneAsync(desk, room: false);
        return 0;
    }

    public static async Task<int> CompareRoomAsync()
    {
        Header();
        foreach (var desk in new[] { DeskKind.RowLock, DeskKind.RedisLua })
            foreach (var room in new[] { false, true }) await OneAsync(desk, room);
        return 0;
    }

    private static void Header()
    {
        Console.WriteLine($"{Phones} phones, {ClickCount:N0} clicks in {ClickSeconds} s (5 % double clicks), {PagesPerSecond} product pages/s next to it, 2 replicas with 40 connections each.");
        Console.WriteLine($"{"desk",-17}{"yes",6}{"sold",6}{"over",6}{"busy %",8}{"left %",8}{"done s",8}{"answ/s",8}{"p50 ms",9}{"p99 ms",9}{"conn",6}{"wasted",9}{"| page before p99",18}{"during p50",12}{"p99",9}{"failed",8}");
    }

    private static async Task OneAsync(DeskKind desk, bool room)
    {
        await using var back = await Shop.BackOfficeAsync(desk);
        var office = back.GetRequiredService<SaleOffice>();
        await using var shop = await Shop.StartAsync(desk, ("WaitingRoom", $"{room}"), ("AdmitPerSecond", "200"));
        await shop.WarmUpAsync(office, room);
        var wasteBefore = await Shop.WasteAsync();

        var crowd = new Crowd();
        using var stop = new CancellationTokenSource();
        var watcher = crowd.WatchConnectionsAsync(stop.Token);
        await office.OpenAsync(Phones);
        var pages = crowd.LookAtProductsAsync(PagesPerSecond, Before + ClickSeconds + 6);
        await Task.Delay(TimeSpan.FromSeconds(Before - Math.Min(Before, crowd.Now)));
        // The door of the waiting room counts from now on, not from the moment the page went online.
        await office.OpenAsync(Phones);
        var started = crowd.Now;
        await crowd.ClickAsync(ClickCount, ClickSeconds, room);
        await pages;
        await stop.CancelAsync();
        await watcher;
        var state = await Shop.QuietAsync(office);
        var waste = await Shop.WasteAsync();

        var clicks = crowd.Clicks;
        var done = clicks.Max(c => c.Second + c.Milliseconds / 1000) - started;
        var decided = clicks.Count(c => c.Outcome is not ("Busy" or "GaveUp" or "NoAnswer"));
        double Share(params string[] outcomes) => 100.0 * clicks.Count(c => outcomes.Contains(c.Outcome)) / clicks.Count;
        var before = crowd.Pages(0, started);
        var during = crowd.Pages(started, started + Math.Max(done, ClickSeconds));
        Console.WriteLine($"{desk + (room ? " + room" : ""),-17}{clicks.Count(c => c.Outcome is "Sold" or "Reserved"),6}{state.Purchases,6}{state.Oversold,6}{Share("Busy"),8:N1}{Share("GaveUp", "NoAnswer"),8:N1}{done,8:N2}{decided / done,8:N0}"
            + $"{Crowd.Percentile(clicks.Select(c => c.Milliseconds), .5),9:N1}{Crowd.Percentile(clicks.Select(c => c.Milliseconds), .99),9:N1}{crowd.PeakBusyConnections,6}{waste.Conflicts + waste.LockAttempts - wasteBefore.Conflicts - wasteBefore.LockAttempts,9:N0}"
            + $"{before.P99,18:N1}{during.P50,12:N1}{during.P99,9:N1}{during.Failed,8}");
        if (room)
        {
            var buys = clicks.Where(c => c.BuyMilliseconds > 0).Select(c => c.BuyMilliseconds).ToArray();
            Console.WriteLine($"{"",17}only {buys.Length} people reached the desk; there p50 {Crowd.Percentile(buys, .5):N1} ms, p99 {Crowd.Percentile(buys, .99):N1} ms");
        }
    }
}
