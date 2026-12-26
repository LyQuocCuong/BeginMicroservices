using ShopFlow.Messaging;
using Wolverine.Attributes;

namespace ShopFlow.Ordering;

// The contract is contracts/shopflow.asyncapi.yaml, not this file. Other services do not reference this assembly.
// MessageIdentity is the CloudEvents "type"; it carries the major version.

/// <summary>Published. A FAT event: everything a subscriber needs about the order, as it was at that moment. No personal data.</summary>
[MessageIdentity("com.shopflow.ordering.order-placed.v1")]
public sealed record OrderPlaced(Guid OrderId, string CustomerId, DateTimeOffset PlacedAt, string Currency, decimal Total, IReadOnlyList<OrderLine> Lines)
{
    public static OrderPlaced From(Order order) => new(order.Id, order.CustomerId, order.PlacedAt, "VND", order.Total, order.Lines);
}

/// <summary>Published. Inventory gives the stock back, Notification tells the customer.</summary>
[MessageIdentity("com.shopflow.ordering.order-cancelled.v1")]
public sealed record OrderCancelled(Guid OrderId, string CustomerId, string Reason);

/// <summary>Received from Payment.</summary>
[MessageIdentity("com.shopflow.payment.payment-settled.v1")]
public sealed record PaymentSettled(Guid OrderId, bool Approved, string? Reason);

public sealed class PaymentSettledHandler(OrderStore orders, Outbox outbox)
{
    public async Task Handle(PaymentSettled settled, CancellationToken ct)
    {
        // Cannot happen through the outbox; if it does, the message belongs in the dead-letter queue, not in the bin.
        var order = await orders.FindAsync(settled.OrderId, ct) ?? throw new InvalidOperationException($"There is no order {settled.OrderId}");
        await outbox.CommitAsync(async (tx, bus) =>
        {
            var changed = await OrderStore.SettleAsync(tx, order.Id, settled.Approved ? Order.Confirmed : Order.Cancelled, ct);
            if (changed && !settled.Approved)
                await bus.PublishAsync(new OrderCancelled(order.Id, order.CustomerId, settled.Reason ?? "payment declined"));
        }, ct);
    }
}
