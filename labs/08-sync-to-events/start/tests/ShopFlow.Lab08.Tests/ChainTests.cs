using System.Net;

namespace ShopFlow.Lab08.Tests;

/// <summary>The checkout as it was. These tests describe the problem of the ticket; they are green from the start.</summary>
public sealed class ChainTests(Containers containers) : ShopTest(containers)
{
    protected override string[] Services => ["catalog", "inventory", "payment", "notification", "ordering"];

    [Fact]
    public async Task The_chain_works_when_every_service_works()
    {
        await StartAsync("loyalty");
        var order = Request();

        (await CheckoutAsync(order, "/checkout-chain")).ShouldBe(HttpStatusCode.Created);

        (await RowsAsync("loyalty", order.OrderId)).ShouldBe(1);
    }

    [Fact]
    public async Task Without_loyalty_points_nobody_can_buy_and_the_card_is_charged_anyway()
    {
        var order = Request();

        (await CheckoutAsync(order, "/checkout-chain")).ShouldBe(HttpStatusCode.ServiceUnavailable);

        (await StatusOfAsync(order.OrderId)).ShouldBeNull();              // no order...
        (await RowsAsync("payment", order.OrderId)).ShouldBe(1);         // ...but the money is gone
        (await RowsAsync("notification", order.OrderId)).ShouldBe(1);    // ...and a "thank you" mail is on its way
    }
}
