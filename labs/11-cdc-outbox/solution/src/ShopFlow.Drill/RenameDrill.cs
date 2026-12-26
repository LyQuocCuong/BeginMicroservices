using Confluent.Kafka;
using ShopFlow.Analytics;
using ShopFlow.Cdc;
using ShopFlow.Ordering;

namespace ShopFlow.Drill;

/// <summary>Break 2: Ordering renames total_amount to amount. Who notices?</summary>
public sealed class RenameDrill(LabStack lab)
{
    public async Task RunAsync()
    {
        await lab.ResetAsync();
        await LabStack.RunAsync(lab.Ordering, "GRANT SELECT ON ordering.orders TO cdc");
        await LabStack.RunAsync(lab.Ordering, "DROP PUBLICATION IF EXISTS raw_orders_pub");
        await LabStack.RunAsync(lab.Ordering, "CREATE PUBLICATION raw_orders_pub FOR TABLE ordering.orders");
        await Topics.CreateAsync(lab.Kafka, "raw.ordering.orders");
        try
        {
            using var raw = lab.ConsumeFromNow("raw.ordering.orders");
            using var events = lab.ConsumeFromNow(Topics.Orders);
            await lab.StartOutboxConnectorAsync();
            await lab.Connect.PutAsync("raw-orders", ConnectClient.Load("raw-orders"));
            await lab.Connect.UntilRunningAsync("raw-orders");

            await RoundAsync("before", new OrderStore(lab.Ordering), raw, events);
            await LabStack.RunAsync(lab.Ordering, "ALTER TABLE ordering.orders RENAME COLUMN total_amount TO amount");
            await RoundAsync("after the rename", new OrderStore(lab.Ordering) { AmountColumn = "amount" }, raw, events);
            Console.WriteLine($"connector raw-orders: {(await lab.Connect.StatusAsync("raw-orders"))!.Task}");
        }
        finally
        {
            await LabStack.RunAsync(lab.Ordering, """
                DO $$ BEGIN
                  IF EXISTS (SELECT FROM information_schema.columns WHERE table_schema = 'ordering' AND table_name = 'orders' AND column_name = 'amount')
                  THEN ALTER TABLE ordering.orders RENAME COLUMN amount TO total_amount; END IF;
                END $$
                """);
        }
    }

    private async Task RoundAsync(string moment, OrderStore store, IConsumer<string, string> raw, IConsumer<string, string> events)
    {
        var sold = (await lab.PlaceAsync(1000, store)).Sum(e => e.Amount);
        var (strict, failed, tolerant, outbox) = (0m, 0, 0m, 0m);
        for (var i = 0; i < 1000; i++)
        {
            var change = Next(raw);
            tolerant += RawOrderReader.Tolerant(change);
            try { strict += RawOrderReader.Strict(change); }
            catch (KeyNotFoundException) { failed++; }
            outbox += OrderEvent.FromJson(Next(events)).Amount;
        }
        Console.WriteLine($"{moment,-17} sold {sold,14:N0} | raw CDC, strict {strict,14:N0} ({failed} errors) | raw CDC, tolerant {tolerant,14:N0} (0 errors) | outbox event {outbox,14:N0}");
    }

    private static string Next(IConsumer<string, string> consumer) =>
        consumer.Consume(TimeSpan.FromSeconds(30))?.Message.Value ?? throw new TimeoutException("no event for 30 s");
}
