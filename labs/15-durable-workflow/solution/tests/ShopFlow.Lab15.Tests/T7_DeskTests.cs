using ShopFlow.Fulfilment;

namespace ShopFlow.Lab15.Tests;

public sealed class T7_DeskTests(LabFixture lab) : FulfilmentTest(lab)
{
    [Fact]
    public async Task The_same_order_twice_at_once_is_one_process()
    {
        var order = Order(months: 12);
        await WithWorkerAsync(async () =>
        {
            await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => Desk.StartAsync(order)));
            await UntilAsync(order, Stage.WaitingForApproval);
            await Desk.DecideAsync(order.OrderId, new(true, "Hoa"));
            await Desk.ResultAsync(order.OrderId);
        });
        Books.Ledger(order.OrderId).Charges.ShouldBe(1);
    }

    [Fact]
    public async Task The_same_order_after_the_end_starts_nothing()
    {
        var order = Order();
        await RunAsync(order);
        var run = (await Desk.Handle(order.OrderId).DescribeAsync()).RunId;
        await Desk.StartAsync(order);
        (await Desk.Handle(order.OrderId).DescribeAsync()).RunId.ShouldBe(run);
    }
}
