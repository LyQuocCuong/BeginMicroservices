using ShopFlow.Messaging;

namespace ShopFlow.Ordering;

/// <summary>Queue ordering.prices, one message at a time: the heartbeat must not overtake the changes sent before it.</summary>
public sealed class PriceFeedHandler(PriceCopy copy)
{
    public async Task Handle(PriceChanged changed)
    {
        await copy.ApplyAsync(new Price(changed.Sku, changed.Amount, changed.Version));
        await copy.HeardAsync(changed.ChangedAt);
    }

    public Task Handle(PriceFeedHeartbeat heartbeat) => copy.HeardAsync(heartbeat.AsOf);
}

/// <summary>The answer of Payment arrives as an event too. Declined: cancel the order and tell everybody.</summary>
public sealed class PaymentSettledHandler(Outbox outbox)
{
    public Task Handle(PaymentSettled settled, CancellationToken ct) => outbox.CommitAsync(async (tx, bus) =>
    {
        var changed = await OrderStore.SettleAsync(tx, settled.OrderId, settled.Approved ? Order.Paid : Order.Cancelled);
        if (changed && !settled.Approved) await bus.PublishAsync(new OrderCancelled(settled.OrderId, settled.Reason ?? "payment declined"));
    }, ct);
}
