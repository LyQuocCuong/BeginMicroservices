using ShopFlow.Messaging;
using Wolverine.Attributes;

namespace ShopFlow.Payment;

// Copied from contracts/shopflow.asyncapi.yaml: only the fields Payment uses, the rest is ignored.

[MessageIdentity("com.shopflow.ordering.order-placed.v1")]
public sealed record OrderPlaced(Guid OrderId, decimal Total);

/// <summary>Published. Owned by Payment.</summary>
[MessageIdentity("com.shopflow.payment.payment-settled.v1")]
public sealed record PaymentSettled(Guid OrderId, bool Approved, string? Reason);

/// <summary>
/// One order is charged at most once, however often the event arrives: the order id is the key here AND at the bank.
/// </summary>
public sealed class OrderPlacedHandler(PaymentStore payments, CardGate cards, Outbox outbox)
{
    public async Task Handle(OrderPlaced order, CancellationToken ct)
    {
        if (await payments.FindAsync(order.OrderId, ct) is not null) return;   // settled, and the answer was published with it

        // Outside any transaction: a slow bank must not hold database connections.
        var answer = await cards.ChargeAsync(order.OrderId.ToString(), order.Total, ct);

        await outbox.CommitAsync(async (tx, bus) =>
        {
            if (await PaymentStore.InsertAsync(tx, new Payment(order.OrderId, order.Total, answer.Approved, answer.Receipt), ct))
                await bus.PublishAsync(new PaymentSettled(order.OrderId, answer.Approved, answer.Approved ? null : "card declined"));
        }, ct);
    }
}
