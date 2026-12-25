using ShopFlow.Streaming;

namespace ShopFlow.Drill;

/// <summary>3,000 orders, 30 of them in a currency that billing does not know yet. What happens to the order of events per key?</summary>
public sealed class PoisonDrill(Lab lab)
{
    public async Task RunAsync(OnPoison policy) => await lab.UsingTopicAsync("drill-poison", async (topic, folder) =>
    {
        await lab.RegisterAsync(topic, OrderSchemas.Text("order-event.v2.avsc"));
        using (var publisher = lab.Publisher(topic, OrderSchemas.V2))
        {
            // Only the payment is in THB: placed and shipped would be fine on their own.
            foreach (var e in SampleOrders.Create(3_000))
                await publisher.EnqueueAsync(e.Type == OrderEventType.OrderPaid && e.OrderId.EndsWith("00") ? e with { Amount = new Money(90_000, "THB") } : e);
            publisher.Flush();
        }

        var options = lab.Options(topic, policy);
        var file = Path.Combine(folder, "billing.db");
        using (var ledger = new Ledger(file, "VND", "SGD"))
        {
            using var consumer = new Deployment(lab, options, OrderSchemas.V2, ledger).Start();
            while (await lab.LagAsync(topic) > 0) await Task.Delay(100);
            await consumer.StopAsync();
            Print($"{policy}", ledger, await lab.EndAsync(OrdersTopic.DeadLettersOf(topic, "billing")));
        }

        // The repair: billing opens an account in THB, then the dead letters are read again.
        using (var ledger = new Ledger(file, "VND", "SGD", "THB"))
        using (var deadLetters = new DeadLetters(lab.Servers, topic, "billing"))
        {
            var result = await new Redriver(options, new OrderReader(lab.Registry, OrderSchemas.V2), ledger, deadLetters).RunAsync(lab.Admin);
            Print($"  after redrive", ledger, result.StillBad);
        }
        static void Print(string what, Ledger ledger, long letters) => Console.WriteLine(
            $"{what,-16} booked {ledger.Report().Events:N0} of 9,000   dead letters {letters,3}   shipped before paid {ledger.Report().Gaps,3}   orders parked {ledger.Report().Parked,3}");
    });
}
