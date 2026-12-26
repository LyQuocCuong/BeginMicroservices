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

        // TODO Lab 18 (3): Pact.V4("Notification", "Ordering", Pacts.Writing()).WithMessageInteractions(): the message is called
        //   "an order was placed". Notification writes a mail with orderId, customerId, total and currency.
        //   Give the message to OrderPlacedHandler.Handle in Verify<OrderPlaced>(...), and look at the mail.
        Assert.Fail("TODO Lab 18 (3)");
    }
}
