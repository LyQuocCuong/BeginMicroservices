using ShopFlow.Streaming;

namespace ShopFlow.Lab10.Tests;

public sealed class ConsumerTests(LabFixture lab) : LabTest(lab)
{
    private static readonly byte[] Garbage = "{\"amount\":100000}"u8.ToArray();

    /// <summary>Three orders, each with events 1, 2, 3. Event 2 of SO-2 is garbage. All in one partition, so the order is known.</summary>
    private async Task PublishWithOneBadEventAsync()
    {
        var publisher = Publisher(OrderSchemas.V1);
        foreach (var sequence in new[] { 1, 2, 3 })
            foreach (var order in new[] { "SO-1", "SO-2", "SO-3" })
                if ((order, sequence) == ("SO-2", 2)) await publisher.PublishRawAsync(order, Garbage, Ct);
                else await publisher.PublishAsync(Event(order, sequence), Ct);
    }

    [Fact]
    public async Task Old_and_new_events_end_in_one_ledger()
    {
        await RegisterAsync(OrderSchemas.Text("order-event.v2.avsc"));
        var (before, after) = (Publisher(OrderSchemas.V1), Publisher(OrderSchemas.V2));
        foreach (var n in Enumerable.Range(1, 20)) await before.PublishAsync(Event($"SO-{n}", 2, 100_000), Ct);
        foreach (var n in Enumerable.Range(21, 20)) await after.PublishAsync(Event($"SO-{n}", 2, 1_000, "SGD"), Ct);
        var ledger = NewLedger();

        await StartAsync(ledger, Reader(OrderSchemas.V2));
        await UntilAsync(() => ledger.Report().Events == 40, "all events are booked");

        ledger.Report().PaidByCurrency.ShouldBe(new Dictionary<string, long> { ["SGD"] = 20_000, ["VND"] = 2_000_000 }, ignoreOrder: true);
    }

    [Fact]
    public async Task Break_without_the_check_the_consumer_is_stuck_at_one_offset()
    {
        var publisher = Publisher(OrderSchemas.V1);
        await publisher.PublishAsync(Event("SO-1", 1), Ct);
        await RegisterSwapWithoutChecksAsync();
        var bad = await Publisher(OrderSchemas.V2Swap).PublishAsync(Event("SO-1", 2), Ct);
        var ledger = NewLedger();

        // Restarting is what Kubernetes does. It does not help: the event is still there.
        for (var restart = 1; restart <= 3; restart++)
        {
            for (var n = 0; n < 10; n++) await publisher.PublishAsync(Event("SO-1", 3), Ct);
            using var old = await StartAsync(ledger, Reader(OrderSchemas.V1), OnPoison.Stop);
            await Should.ThrowAsync<PoisonException>(() => old.ExecuteTask!);

            var stuck = (await Admin.LagAsync(Lab.Servers, "billing", Topic)).Single(p => p.Partition == bad.Partition.Value);
            (stuck.Next, stuck.Lag).ShouldBe((bad.Offset.Value, 1 + restart * 10));
        }

        // The fix: a consumer that knows both shapes continues at exactly that offset.
        await StartAsync(ledger, Reader(OrderSchemas.V2), OnPoison.Stop);
        await UntilAsync(async () => await LagAsync() == 0, "the lag is zero");
        ledger.Report().Events.ShouldBe(32);
    }

    [Fact]
    public async Task A_bad_event_is_put_aside_and_the_others_go_on()
    {
        await PublishWithOneBadEventAsync();
        var ledger = NewLedger();

        await StartAsync(ledger, Reader(OrderSchemas.V2), OnPoison.DeadLetter);
        await UntilAsync(async () => await LagAsync() == 0, "the lag is zero");

        ledger.Report().Events.ShouldBe(8);
        var letter = ReadDeadLetters().ShouldHaveSingleItem();
        letter.Message.Key.ShouldBe("SO-2");
        letter.Message.Value.ShouldBe(Garbage);
        (Header(letter, "dlq.topic"), Header(letter, "dlq.group"), Header(letter, "dlq.reason"), Header(letter, "dlq.attempts"))
            .ShouldBe((Topic, "billing", "PoisonException", "1"));
        long.Parse(Header(letter, "dlq.offset")).ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task Skipping_one_event_breaks_the_order_of_its_key_parking_does_not()
    {
        await PublishWithOneBadEventAsync();
        var (skipping, parking) = (NewLedger(), NewLedger());

        using (var consumer = await StartAsync(skipping, Reader(OrderSchemas.V2), OnPoison.DeadLetter))
        {
            await UntilAsync(async () => await LagAsync() == 0, "the lag is zero");
            await consumer.StopAsync(Ct);
        }
        await Admin.DeleteGroupsAsync(["billing"]);        // the second run reads everything again
        await StartAsync(parking, Reader(OrderSchemas.V2), OnPoison.ParkOrder);
        await UntilAsync(async () => await LagAsync() == 0, "the lag is zero again");

        skipping.Report().ShouldSatisfyAllConditions(r => r.Events.ShouldBe(8), r => r.Gaps.ShouldBe(1));       // SO-2: shipped, but never paid
        parking.Report().ShouldSatisfyAllConditions(r => r.Events.ShouldBe(7), r => r.Gaps.ShouldBe(0), r => r.Parked.ShouldBe(1));
        ReadDeadLetters().Select(l => Header(l, "dlq.reason")).ShouldBe(["PoisonException", "PoisonException", "OrderParked"]);
    }

    [Fact]
    public async Task After_the_repair_the_dead_letters_are_booked_in_order()
    {
        await RegisterAsync(OrderSchemas.Text("order-event.v2.avsc"));
        var publisher = Publisher(OrderSchemas.V2);
        foreach (var sequence in new[] { 1, 2, 3 }) await publisher.PublishAsync(Event("SO-1", sequence, 900, "THB"), Ct);
        var closed = NewLedger("VND");
        using (var consumer = await StartAsync(closed, Reader(OrderSchemas.V2)))
        {
            await UntilAsync(async () => await LagAsync() == 0, "the lag is zero");
            var redriver = new Redriver(Options(), Reader(OrderSchemas.V2), closed, NewDeadLetters());
            await Should.ThrowAsync<InvalidOperationException>(() => redriver.RunAsync(Admin));     // the consumer is still running
            await consumer.StopAsync(Ct);
        }
        closed.Report().ShouldSatisfyAllConditions(r => r.Events.ShouldBe(0), r => r.Parked.ShouldBe(1));

        // Not repaired yet: everything goes back to the dead-letter topic, still in order.
        (await new Redriver(Options(), Reader(OrderSchemas.V2), closed, NewDeadLetters()).RunAsync(Admin)).ShouldBe(new RedriveResult(0, 3));
        // Billing opens an account in Thailand.
        var open = NewLedger("VND", "THB");
        open.Park("SO-1");
        (await new Redriver(Options(), Reader(OrderSchemas.V2), open, NewDeadLetters()).RunAsync(Admin)).ShouldBe(new RedriveResult(3, 0));

        open.Report().ShouldSatisfyAllConditions(r => r.Events.ShouldBe(3), r => r.Gaps.ShouldBe(0), r => r.Parked.ShouldBe(0));
    }

    [Fact]
    public async Task An_outage_sends_nothing_to_the_dead_letters()
    {
        var publisher = Publisher(OrderSchemas.V1);
        foreach (var n in Enumerable.Range(1, 10)) await publisher.PublishAsync(Event($"SO-{n}", 1), Ct);
        var ledger = NewLedger();
        var registry = new FlakyReader(Reader(OrderSchemas.V2), failures: 8);       // more than MaxAttempts

        await StartAsync(ledger, registry);
        await UntilAsync(() => ledger.Report().Events == 10, "all events are booked after the outage");

        ReadDeadLetters().ShouldBeEmpty();
    }

    private sealed class FlakyReader(IOrderReader inner, int failures) : IOrderReader
    {
        public OrderEvent Read(byte[] value) => failures-- > 0 ? throw new HttpRequestException("Connection refused") : inner.Read(value);
    }
}
