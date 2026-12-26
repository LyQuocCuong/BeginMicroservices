using System.Diagnostics;
using ShopFlow.Fulfilment;
using static ShopFlow.Drill.Bench;

namespace ShopFlow.Drill;

public static class Crash
{
    private const int Orders = 50;

    public static async Task RunAsync(Bench bench, bool heartbeat)
    {
        var policy = FulfilmentPolicy.Standard with { CarrierHeartbeat = heartbeat ? TimeSpan.FromSeconds(5) : null };
        bench.Books.CarrierTakes = TimeSpan.FromSeconds(3);
        await bench.StartWorkerAsync();

        var orders = Enumerable.Range(0, Orders).Select(i => Order("crash", i, 0, policy)).ToList();
        foreach (var order in orders) { await bench.Desk.StartAsync(order); await Task.Delay(40); }   // spread over about 2 seconds
        var before = orders.Select(o => bench.Books.Ledger(o.OrderId)).ToList();
        bench.KillWorker();
        Say($"killed with: {before.Count(l => l.Charges == 0)} not charged, {before.Count(l => l.Charges > 0 && l.Mails.Count == 0)} charged and not finished, {before.Count(l => l.Mails.Count > 0)} finished");

        var clock = Stopwatch.StartNew();
        await bench.StartWorkerAsync();
        var results = await Task.WhenAll(orders.Select(o => bench.Desk.ResultAsync(o.OrderId)));
        var after = orders.Select(o => bench.Books.Ledger(o.OrderId)).ToList();
        Say($"heartbeat {(heartbeat ? "5 s" : "none")}: all finished {clock.Elapsed.TotalSeconds:N1} s after the restart; shipped {results.Count(r => r.Tracking is not null)}, charged {after.Sum(l => l.Charges)} times for {Orders} orders, mails {after.Sum(l => l.Mails.Count)}");
    }
}
