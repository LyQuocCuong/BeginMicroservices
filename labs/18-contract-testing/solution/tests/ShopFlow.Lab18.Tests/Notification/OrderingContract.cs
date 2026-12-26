using PactNet;
using PactNet.Matchers;
using ShopFlow.Notification;

namespace ShopFlow.Lab18.Tests.Notification;

/// <summary>What Notification needs from the event OrderPlaced. Lives in the repository of Notification.</summary>
public sealed class OrderingContract
{
    [Fact]
    public void T3_An_order_was_placed()
    {
        Pacts.StartAgain("Notification-Ordering.json");

        Pact.V4("Notification", "Ordering", Pacts.Writing()).WithMessageInteractions()
            .ExpectsToReceive("an order was placed")
            .WithJsonContent(new
            {
                orderId = Match.Regex("0197a1b2-0000-7000-8000-000000000001", "^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$"),
                customerId = Match.Type("lan"),
                total = Match.Number(385_000),
                currency = Match.Regex("VND", "^[A-Z]{3}$")
            })
            .Verify<OrderPlaced>(e => OrderPlacedHandler.Handle(e)
                .ShouldBe(new Mail("lan", "Order 0197a1b2", "Thank you. You pay 385,000 VND.")));
    }
}
