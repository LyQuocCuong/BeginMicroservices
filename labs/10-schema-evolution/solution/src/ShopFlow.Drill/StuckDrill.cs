using System.Diagnostics;
using System.Text;
using ShopFlow.Streaming;

namespace ShopFlow.Drill;

/// <summary>Break 1. One schema change without the check, or one single bad event. Two consumers without a plan for poison.</summary>
public sealed class StuckDrill(Lab lab)
{
    public Task RunAsync(bool everyEvent) => lab.UsingTopicAsync("drill-stuck", async (topic, folder) =>
    {
        using var ledger = new Ledger(Path.Combine(folder, "billing.db"));
        using var v1 = lab.Publisher(topic, OrderSchemas.V1);
        await v1.PublishAsync(SampleOrders.Create(1).First());                      // the first event also loads schema and topic data
        List<Deployment> running = [.. Enumerable.Range(0, 2).Select(_ => new Deployment(lab, lab.Options(topic, OnPoison.Stop), OrderSchemas.V1, ledger).Start())];
        while (await lab.LagAsync(topic) > 0) await Task.Delay(200);

        var ordering = new OrderingService(v1).Start();
        var clock = Stopwatch.StartNew();
        await PrintAsync("");
        await UntilAsync(5);
        await PrintAsync("");

        using var swap = everyEvent ? await SwapAsync() : null;
        if (swap is not null) ordering.Deploy(swap, abroad: true);
        else await v1.PublishRawAsync("SO-9999999", Encoding.UTF8.GetBytes("""{"orderId":"SO-9999999","amount":{"value":1250,"currency":"SGD"}}"""));
        Console.WriteLine(everyEvent ? "         --- checks off, Ordering sends amount as an object ---" : "         --- a script sends ONE event as JSON ---");
        for (var second = 10; second <= 30; second += 5) { await UntilAsync(second); await PrintAsync($"crashes {running.Sum(d => d.Crashes)}"); }
        Console.WriteLine($"         {running.Select(d => d.LastError).First(e => e is not null)}");

        Console.WriteLine(everyEvent ? "         --- fix: consumers that know version 2 ---" : "         --- fix: consumers with a dead-letter topic ---");
        foreach (var d in running) await d.StopAsync();
        var fixedAt = clock.Elapsed;
        var behind = await lab.LagAsync(topic);
        var policy = everyEvent ? OnPoison.Stop : OnPoison.ParkOrder;
        List<Deployment> repaired = [.. Enumerable.Range(0, 2).Select(_ => new Deployment(lab, lab.Options(topic, policy), everyEvent ? OrderSchemas.V2 : OrderSchemas.V1, ledger).Start())];
        while (await lab.LagAsync(topic) > OrderingService.PerSecond) await Task.Delay(50);
        Console.WriteLine($"         {behind:N0} events behind, caught up {(clock.Elapsed - fixedAt).TotalSeconds:F1} s after the new consumers started");
        await ordering.StopAsync();
        v1.Flush();
        swap?.Flush();
        while (await lab.LagAsync(topic) > 0) await Task.Delay(100);
        foreach (var d in repaired) await d.StopAsync();
        Console.WriteLine($"booked {ledger.Report().Events:N0} of {await lab.EndAsync(topic):N0}   gaps {ledger.Report().Gaps}   parked {ledger.Report().Parked}");
        foreach (var d in running.Concat(repaired)) d.Dispose();

        async Task UntilAsync(int second) { if (TimeSpan.FromSeconds(second) - clock.Elapsed is { Ticks: > 0 } rest) await Task.Delay(rest); }
        async Task PrintAsync(string more)
        {
            var lag = await lab.Admin.LagAsync(lab.Servers, "billing", topic);
            Console.WriteLine($"{clock.Elapsed.TotalSeconds,5:F0} s   lag {lag.Sum(p => p.Lag),7:N0}   per partition {string.Join(' ', lag.Select(p => $"{p.Lag,5}"))}   next offset {string.Join(' ', lag.Select(p => $"{p.Next,5}"))}   {more}");
        }
        async Task<OrderPublisher> SwapAsync()
        {
            await lab.SetLevelAsync(topic, "NONE");
            await lab.RegisterAsync(topic, OrderSchemas.Text("order-event.v2-swap.avsc"));
            return lab.Publisher(topic, OrderSchemas.V2Swap);
        }
    });
}
