using System.Diagnostics;
using ShopFlow.Fulfilment;
using static ShopFlow.Drill.Bench;

namespace ShopFlow.Drill;

public static class Waiting
{
    private const int Orders = 1000;

    public static async Task RunAsync(Bench bench)
    {
        var worker = await bench.StartWorkerAsync();
        Say($"worker without orders: {await MemoryAsync(worker)} MB");
        var orders = Enumerable.Range(0, Orders).Select(i => Order("wait", i, 12, FulfilmentPolicy.Standard)).ToList();
        var clock = Stopwatch.StartNew();
        await Parallel.ForEachAsync(orders, new ParallelOptions { MaxDegreeOfParallelism = 50 }, async (o, _) => await bench.Desk.StartAsync(o));
        while (orders.Any(o => bench.Books.Ledger(o.OrderId).Mails.Count == 0)) await Task.Delay(100);
        Say($"{Orders:N0} orders wait for approval after {clock.Elapsed.TotalSeconds:N1} s; worker {await MemoryAsync(worker)} MB");

        bench.KillWorker();
        worker = await bench.StartWorkerAsync();
        var cpu = worker.TotalProcessorTime;
        await Task.Delay(5000);
        worker.Refresh();
        Say($"new worker, {Orders:N0} orders still waiting: {await MemoryAsync(worker)} MB, {(worker.TotalProcessorTime - cpu).TotalMilliseconds / 50:N1}% of one core");

        clock.Restart();
        var refused = 0;
        await Parallel.ForEachAsync(orders, new ParallelOptions { MaxDegreeOfParallelism = 50 }, async (o, _) =>
        {
            if (await bench.Desk.DecideAsync(o.OrderId, new(true, "Hoa")) is not null) Interlocked.Increment(ref refused);
        });
        Say($"all approved after {clock.Elapsed.TotalSeconds:N1} s (refused: {refused})");
        await Parallel.ForEachAsync(orders, new ParallelOptions { MaxDegreeOfParallelism = 200 }, async (o, _) => await bench.Desk.ResultAsync(o.OrderId));
        Say($"all shipped after {clock.Elapsed.TotalSeconds:N1} s; charged {orders.Sum(o => bench.Books.Ledger(o.OrderId).Charges):N0} times; worker {await MemoryAsync(worker)} MB");
    }

    private static async Task<long> MemoryAsync(Process process)
    {
        await Task.Delay(1000);
        process.Refresh();
        return process.PrivateMemorySize64 / 1024 / 1024;
    }
}
