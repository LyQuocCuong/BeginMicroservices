using ShopFlow.ByHand;
using ShopFlow.Fulfilment;

namespace ShopFlow.Lab15.Tests;

/// <summary>The version without Temporal can do the same, so the comparison in the README is fair.</summary>
[Collection(nameof(ByHandTests))]
public sealed class ByHandTests(LabFixture lab) : FulfilmentTest(lab)
{
    private HandStore Store => new(Lab.Database);

    private async Task<Row> RunByHandAsync(FulfilmentOrder order, Func<Task>? meanwhile = null)
    {
        await Store.StartAsync(order);
        using var stop = new CancellationTokenSource();
        var worker = new HandWorker(Store, Shop).RunAsync(4, stop.Token);
        if (meanwhile is not null) await meanwhile();
        await UntilAsync(async () => (await Store.FindAsync(order.OrderId))!.Step is Step.Done or Step.Refused, "the order is finished");
        await stop.CancelAsync();
        await worker;
        return (await Store.FindAsync(order.OrderId))!;
    }

    [Fact]
    public async Task Shipped_after_an_approval_and_a_lost_reply()
    {
        Books.Trouble("payments", "lose-reply", 1);
        var order = Order(months: 12);
        var row = await RunByHandAsync(order, () => UntilAsync(() => Store.DecideAsync(order.OrderId, new(true, "Hoa")), "the decision is accepted"));
        row.Tracking.ShouldBe($"SHIP-{order.OrderId}");
        Books.Ledger(order.OrderId).Charges.ShouldBe(1);
        (await Store.DecideAsync(order.OrderId, new(false, "Nam"))).ShouldBeFalse();
    }

    [Fact]
    public async Task Undone_when_the_carrier_refuses()
    {
        var order = Order("no-address");
        (await RunByHandAsync(order)).Reason.ShouldBe("Carrier refused the address");
        var ledger = Books.Ledger(order.OrderId);
        (ledger.Reserved, ledger.Charged, ledger.Refunded, ledger.Shipped).ShouldBe((0, 500m, 500m, false));
    }

    [Fact]
    public async Task Reminded_once_and_then_refused()
    {
        var order = Order(months: 12, policy: Patient with { RemindAfter = TimeSpan.FromSeconds(1), Deadline = TimeSpan.FromSeconds(3) });
        (await RunByHandAsync(order)).Reason.ShouldBe("Nobody approved in time");
        Books.Ledger(order.OrderId).Mails.ShouldBe(["please-approve", "reminder", "refused"]);
    }

    [Fact]
    public async Task Cancelled_while_waiting()
    {
        var order = Order(months: 12);
        var row = await RunByHandAsync(order, async () =>
        {
            await UntilAsync(async () => (await Store.FindAsync(order.OrderId))!.Step == Step.WaitApproval, "waiting");
            await Store.CancelAsync(order.OrderId, "changed my mind");
        });
        row.Reason.ShouldBe("Cancelled: changed my mind");
    }
}
