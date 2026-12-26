using ShopFlow.Fulfilment;

namespace ShopFlow.Lab15.Tests;

public sealed class T4_ApprovalTests(LabFixture lab) : FulfilmentTest(lab)
{
    [Fact]
    public async Task No_money_moves_before_somebody_says_yes()
    {
        var order = Order(months: 12);
        await WithWorkerAsync(async () =>
        {
            await Desk.StartAsync(order);
            await UntilAsync(order, Stage.WaitingForApproval);
            Books.Ledger(order.OrderId).Charges.ShouldBe(0);
            (await Desk.DecideAsync(order.OrderId, new(true, "Hoa"))).ShouldBeNull();
            (await Desk.ResultAsync(order.OrderId)).Reason.ShouldBeNull();
        });
        Books.Ledger(order.OrderId).Mails.ShouldBe(["please-approve", "shipped"]);
    }

    [Fact]
    public async Task A_no_gives_the_stock_back()
    {
        var order = Order(months: 12);
        await WithWorkerAsync(async () =>
        {
            await Desk.StartAsync(order);
            await UntilAsync(order, Stage.WaitingForApproval);
            await Desk.DecideAsync(order.OrderId, new(false, "Nam"));
            (await Desk.ResultAsync(order.OrderId)).Reason.ShouldBe("Refused by Nam");
        });
        Books.Ledger(order.OrderId).Reserved.ShouldBe(0);
    }

    [Fact]
    public async Task Silence_means_one_reminder_and_then_no()
    {
        var order = Order(months: 12, policy: Patient with { RemindAfter = TimeSpan.FromSeconds(1), Deadline = TimeSpan.FromSeconds(3) });
        (await RunAsync(order)).Reason.ShouldBe("Nobody approved in time");
        var ledger = Books.Ledger(order.OrderId);
        ledger.Mails.ShouldBe(["please-approve", "reminder", "refused"]);
        ledger.Reserved.ShouldBe(0);
    }

    [Fact]
    public async Task The_second_approver_hears_that_it_is_too_late()
    {
        // The bank opens much later, so the order is still running when the second answer comes.
        var order = Order(months: 12, policy: Patient with { ChargeNotBefore = DateTimeOffset.UtcNow.AddMinutes(5) });
        await WithWorkerAsync(async () =>
        {
            await Desk.StartAsync(order);
            (await Desk.DecideAsync("SO-unknown", new(true, "Hoa"))).ShouldBe("The order is finished or unknown.");
            await UntilAsync(order, Stage.WaitingForApproval);
            (await Desk.DecideAsync(order.OrderId, new(true, "Hoa"))).ShouldBeNull();
            (await Desk.DecideAsync(order.OrderId, new(false, "Nam")))!.ShouldNotBeNullOrEmpty();
            (await Desk.StatusAsync(order.OrderId)).DecidedBy.ShouldBe("Hoa");
        });
    }

    [Fact]
    public async Task The_customer_can_cancel_while_waiting()
    {
        var order = Order(months: 12);
        await WithWorkerAsync(async () =>
        {
            await Desk.StartAsync(order);
            await UntilAsync(order, Stage.WaitingForApproval);
            await Desk.CancelAsync(order.OrderId, "changed my mind");
            (await Desk.ResultAsync(order.OrderId)).Reason.ShouldBe("Cancelled: changed my mind");
        });
        (Books.Ledger(order.OrderId).Reserved, Books.Ledger(order.OrderId).Charges).ShouldBe((0, 0));
    }

    [Fact]
    public async Task Nobody_is_at_home_and_the_order_still_waits()
    {
        var order = Order(months: 12);
        await WithWorkerAsync(async () => { await Desk.StartAsync(order); await UntilAsync(order, Stage.WaitingForApproval); });
        // No worker is running now. The signal waits in Temporal until one is back.
        await Desk.CancelAsync(order.OrderId, "sent while the service was down");
        await WithWorkerAsync(async () => (await Desk.ResultAsync(order.OrderId)).Reason.ShouldBe("Cancelled: sent while the service was down"));
    }
}
