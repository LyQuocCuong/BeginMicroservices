using System.Diagnostics;
using Npgsql;
using ShopFlow.ByHand;
using ShopFlow.Fulfilment;
using static ShopFlow.Drill.Bench;

namespace ShopFlow.Drill;

/// <summary>The same cash order (reserve, fraud check, charge, ship, mail) in three ways. All neighbours answer at once.</summary>
public static class Price
{
    public static async Task RunAsync(Bench bench)
    {
        await using var database = NpgsqlDataSource.Create($"Host={Setting("Lab__Database", "localhost;Port=21512")};Username=shopflow;Password=shopflow_dev;Database=fulfilment;GSS Encryption Mode=Disable");
        var store = new HandStore(database);
        await store.CreateSchemaAsync();
        using var stop = new CancellationTokenSource();
        var byHand = new HandWorker(store, bench.Shop).RunAsync(20, stop.Token);
        await bench.StartWorkerAsync();

        Dictionary<string, Func<FulfilmentOrder, Task>> ways = new()
        {
            ["direct calls"] = order => DirectAsync(bench.Shop, order),
            ["by hand"] = async order =>
            {
                await store.StartAsync(order);
                while ((await store.FindAsync(order.OrderId))!.Step != Step.Done) await Task.Delay(5);
            },
            ["Temporal"] = async order => { await bench.Desk.StartAsync(order); await bench.Desk.ResultAsync(order.OrderId); },
        };
        foreach (var (name, run) in ways) await MeasureAsync("warmup-" + name[..2], 100, 10, run);
        foreach (var (name, run) in ways)
            foreach (var parallel in new[] { 1, 20 })
            {
                var (times, perSecond) = await MeasureAsync($"{name[..2]}{parallel}", parallel == 1 ? 100 : 1000, parallel, run);
                Say($"{name,-13} {parallel,2} at a time: p50 {times[times.Count / 2],7:N1} ms, p95 {times[times.Count * 95 / 100],7:N1} ms, {perSecond,6:N0} orders/s");
            }
        await stop.CancelAsync();
        await byHand;

        var events = (await bench.Desk.Handle($"SO-{Run}-Te1-0").FetchHistoryAsync()).Events;
        Say($"history of one order: {events.Count} events, {events.Sum(e => e.CalculateSize()):N0} bytes");
    }

    private static async Task DirectAsync(ShopClient shop, FulfilmentOrder order)
    {
        await shop.ReserveAsync(order.OrderId, order.Sku, order.Quantity);
        await shop.IsHonestAsync(order.OrderId);
        await shop.ChargeAsync(order.OrderId, order.DownPayment, order.OrderId);
        await shop.BookAsync(order.OrderId);
        await shop.ShipmentAsync(order.OrderId);
        await shop.MailAsync(order.OrderId, order.OrderId, "shipped");
    }

    private static async Task<(List<double> Times, double PerSecond)> MeasureAsync(string kind, int orders, int parallel, Func<FulfilmentOrder, Task> run)
    {
        var times = new System.Collections.Concurrent.ConcurrentBag<double>();
        var clock = Stopwatch.StartNew();
        await Parallel.ForEachAsync(Enumerable.Range(0, orders), new ParallelOptions { MaxDegreeOfParallelism = parallel }, async (i, _) =>
        {
            var one = Stopwatch.StartNew();
            await run(Order(kind, i, 0, FulfilmentPolicy.Standard));
            times.Add(one.Elapsed.TotalMilliseconds);
        });
        return ([.. times.Order()], orders / clock.Elapsed.TotalSeconds);
    }
}
