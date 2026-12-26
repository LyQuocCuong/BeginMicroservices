using ShopFlow.Messaging;
using Wolverine;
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

/// <summary>
/// Appended to the log of all orders (Kafka), for everybody who builds his own view of them. The WHOLE order after the change, so
/// the highest version is all a reader needs. The log is kept for ever: nothing personal and no free text goes in.
/// </summary>
[MessageIdentity("com.shopflow.ordering.order-changed.v1")]
public sealed record OrderChanged(
    Guid OrderId, int Version, DateTimeOffset ChangedAt, string CustomerId, string Status, DateTimeOffset PlacedAt, string Currency, decimal Total,
    IReadOnlyList<OrderLine> Lines)
{
    public static OrderChanged From(Order order, DateTimeOffset changedAt) =>
        new(order.Id, order.Version, changedAt, order.CustomerId, order.Status, order.PlacedAt, "VND", order.Total, order.Lines);
}

/// <summary>From the outbox to the log. The event id stays the same when the append is repeated.</summary>
public sealed class OrderChangedHandler(OrderLog log)
{
    public Task Handle(OrderChanged changed, Envelope envelope, CancellationToken ct) => log.AppendAsync(envelope.Id, changed, ct);
}

/// <summary>Received from Payment.</summary>
[MessageIdentity("com.shopflow.payment.payment-settled.v1")]
public sealed record PaymentSettled(Guid OrderId, bool Approved, string? Reason);

public sealed class PaymentSettledHandler(OrderStore orders, Outbox outbox, TimeProvider clock)
{
    public async Task Handle(PaymentSettled settled, CancellationToken ct)
    {
        // Cannot happen through the outbox; if it does, the message belongs in the dead-letter queue, not in the bin.
        var order = await orders.FindAsync(settled.OrderId, ct) ?? throw new InvalidOperationException($"There is no order {settled.OrderId}");
        await outbox.CommitAsync(async (tx, bus) =>
        {
            var status = settled.Approved ? Order.Confirmed : Order.Cancelled;
            if (await OrderStore.SettleAsync(tx, order.Id, status, ct) is not { } version) return;
            await bus.PublishAsync(OrderChanged.From(order with { Status = status, Version = version }, clock.GetUtcNow()));
            if (!settled.Approved)
                await bus.PublishAsync(new OrderCancelled(order.Id, order.CustomerId, settled.Reason ?? "payment declined"));
        }, ct);
    }
}
