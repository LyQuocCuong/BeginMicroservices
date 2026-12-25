using System.Diagnostics;
using ShopFlow.Streaming;

namespace ShopFlow.Drill;

/// <summary>Version 1 → version 2 while Ordering sends 500 events per second and two billing consumers run.</summary>
public sealed class MigrateDrill(Lab lab)
{
    public Task RunAsync(bool consumersFirst) => lab.UsingTopicAsync("drill-migrate", async (topic, folder) =>
    {
        Console.WriteLine(consumersFirst ? "consumers first, then the producer" : "producer first, then the consumers");
        using var ledger = new Ledger(Path.Combine(folder, "billing.db"));
        using var v1 = lab.Publisher(topic, OrderSchemas.V1);
        foreach (var e in SampleOrders.Create(2_000)) await v1.EnqueueAsync(e);      // history: 6,000 events of version 1
        v1.Flush();

        var options = lab.Options(topic, OnPoison.Stop);
        Deployment New(Avro.RecordSchema schema) => new Deployment(lab, options, schema, ledger).Start();
        List<Deployment> running = [New(OrderSchemas.V1), New(OrderSchemas.V1)], all = [.. running];
        while (await lab.LagAsync(topic) > 0) await Task.Delay(200);

        var ordering = new OrderingService(v1).Start();
        var clock = Stopwatch.StartNew();
        using var stop = new CancellationTokenSource();
        long maxLag = 0, booked = ledger.Report().Events;
        var (lastMove, standstill) = (clock.Elapsed, TimeSpan.Zero);
        var watch = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                maxLag = Math.Max(maxLag, await lab.LagAsync(topic));
                var now = ledger.Report().Events;
                if (now > booked) { (booked, lastMove) = (now, clock.Elapsed); }
                else if (clock.Elapsed - lastMove > standstill) standstill = clock.Elapsed - lastMove;
                await Task.Delay(50);
            }
        });
        void Say(string what) => Console.WriteLine($"{clock.Elapsed.TotalSeconds,5:F1} s   {what}");

        await Task.Delay(3_000);
        await lab.RegisterAsync(topic, OrderSchemas.Text("order-event.v2.avsc"));
        Say("version 2 registered");
        using var v2 = lab.Publisher(topic, OrderSchemas.V2);

        if (consumersFirst) { await ReplaceConsumersAsync(); DeployProducer(); }
        else { DeployProducer(); await Task.Delay(8_000); Say($"lag {await lab.LagAsync(topic):N0}, crashes {all.Sum(d => d.Crashes)}: {all.Select(d => d.LastError).FirstOrDefault(e => e is not null)}"); await ReplaceConsumersAsync(); }

        await Task.Delay(5_000);
        await ordering.StopAsync();
        v1.Flush();
        v2.Flush();
        while (await lab.LagAsync(topic) > 0) await Task.Delay(100);
        await stop.CancelAsync();
        await watch;
        foreach (var d in running) await d.StopAsync();
        var total = await lab.EndAsync(topic);
        var report = ledger.Report();
        Console.WriteLine($"highest lag {maxLag:N0}   longest standstill {standstill.TotalSeconds:F1} s   crashes {all.Sum(d => d.Crashes)}   booked {report.Events:N0} of {total:N0}   gaps {report.Gaps}");

        // A team that starts tomorrow reads the whole topic: events of both versions.
        using var fresh = new Ledger(Path.Combine(folder, "fresh.db"));
        using var newTeam = new Deployment(lab, lab.Options(topic, OnPoison.Stop, "new-team"), OrderSchemas.V2, fresh).Start();
        while (await lab.LagAsync(topic, "new-team") > 0) await Task.Delay(200);
        await newTeam.StopAsync();
        Console.WriteLine($"a new group reads everything from the start: {fresh.Report().Events:N0} events, {string.Join(", ", fresh.Report().PaidByCurrency.Select(p => $"{p.Value:N0} {p.Key}"))}");
        foreach (var d in all) d.Dispose();

        async Task ReplaceConsumersAsync()
        {
            for (var i = 0; i < running.Count; i++)
            {
                await running[i].StopAsync();
                running[i] = New(OrderSchemas.V2);
                all.Add(running[i]);
                Say($"consumer {i + 1} runs version 2");
                await Task.Delay(2_000);
            }
        }
        void DeployProducer() { ordering.Deploy(v2, abroad: true); Say("Ordering sends version 2, 10% of the orders in SGD"); }
    });
}
