using ShopFlow.Fulfilment;
using Temporalio.Client;
using Temporalio.Exceptions;

namespace ShopFlow.Lab15.Tests;

public sealed class T3_StepTests(LabFixture lab) : FulfilmentTest(lab)
{
    [Fact]
    public async Task A_cash_order_is_shipped()
    {
        var order = Order();
        (await RunAsync(order)).ShouldBe(new($"SHIP-{order.OrderId}", null));
        var ledger = Books.Ledger(order.OrderId);
        (ledger.Reserved, ledger.Charges, ledger.Charged, ledger.Refunded, ledger.Shipped).ShouldBe((1, 1, 500m, 0m, true));
        ledger.Mails.ShouldBe(["shipped"]);
    }

    [Fact]
    public async Task A_declined_card_gives_the_stock_back()
    {
        Books.SetStock("PHONE", 5);
        var order = Order("no-money");
        (await RunAsync(order)).Reason.ShouldBe("Card declined");
        var ledger = Books.Ledger(order.OrderId);
        (ledger.Reserved, ledger.Charges, ledger.Shipped).ShouldBe((0, 0, false));
        ledger.Mails.ShouldBe(["refused"]);
    }

    [Fact]
    public async Task When_the_last_step_fails_everything_is_undone_backwards()
    {
        var order = Order("no-address");
        (await RunAsync(order)).Reason.ShouldBe("Carrier refused the address");
        var ledger = Books.Ledger(order.OrderId);
        (ledger.Reserved, ledger.Charged, ledger.Refunded, ledger.Shipped).ShouldBe((0, 500m, 500m, false));
        (await ActivitiesOfAsync(order)).TakeLast(4).ShouldBe(["CancelShipment", "Refund", "ReleaseStock", "Mail"]);
    }

    [Fact]
    public async Task Payment_down_and_a_lost_reply_cost_time_but_no_money()
    {
        Books.Trouble("payments", "down", 2);
        var first = Order();
        (await RunAsync(first)).Reason.ShouldBeNull();
        Books.Trouble("payments", "lose-reply", 2);
        var second = Order();
        (await RunAsync(second)).Reason.ShouldBeNull();
        (Books.Ledger(first.OrderId).Charges, Books.Ledger(second.OrderId).Charges).ShouldBe((1, 1));
    }

    [Fact]
    public async Task An_operator_who_cancels_the_workflow_does_not_stop_the_undo()
    {
        Books.CarrierTakes = TimeSpan.FromMinutes(10);
        var order = Order();
        await WithWorkerAsync(async () =>
        {
            await Desk.StartAsync(order);
            await UntilAsync(order, Stage.Shipping);
            await UntilAsync(() => Task.FromResult(Books.Ledger(order.OrderId).Shipped), "the shipment is requested");
            await Desk.Handle(order.OrderId).CancelAsync();
            var e = await Should.ThrowAsync<WorkflowFailedException>(() => Desk.ResultAsync(order.OrderId).WaitAsync(TimeSpan.FromSeconds(40)));
            e.InnerException.ShouldBeOfType<CanceledFailureException>();
        });
        var ledger = Books.Ledger(order.OrderId);
        (ledger.Reserved, ledger.Charged, ledger.Refunded, ledger.Shipped).ShouldBe((0, 500m, 500m, false));
    }

    [Fact]
    public async Task The_workflow_asks_for_heartbeats()
    {
        var order = Order();
        await RunAsync(order);
        var booking = (await Desk.Handle(order.OrderId).FetchHistoryAsync()).Events.Select(e => e.ActivityTaskScheduledEventAttributes)
            .Single(a => a?.ActivityType.Name == "BookShipment");
        booking.HeartbeatTimeout.ToTimeSpan().ShouldBe(TimeSpan.FromSeconds(5));
    }

    private async Task<List<string>> ActivitiesOfAsync(FulfilmentOrder order) => (await Desk.Handle(order.OrderId).FetchHistoryAsync()).Events
        .Where(e => e.ActivityTaskScheduledEventAttributes is not null).Select(e => e.ActivityTaskScheduledEventAttributes.ActivityType.Name).ToList();
}
