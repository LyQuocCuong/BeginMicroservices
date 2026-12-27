using ShopFlow.Messaging;
using ShopFlow.ServiceDefaults.Telemetry;

namespace ShopFlow.Ordering;

public sealed record Cancellation(string Reason);

/// <summary>
/// The end of a pending order: Confirmed or Cancelled, once. Two sides may ask, Payment by an event and Fulfilment by a call. The
/// first one wins, and only the first one is announced.
/// </summary>
public sealed class SettleOrder(Outbox outbox, TimeProvider clock)
{
    /// <param name="cancelledBecause">Null: confirmed. The customer reads this text.</param>
    public Task HandleAsync(Order order, string? cancelledBecause, CancellationToken ct) => outbox.CommitAsync(async (tx, bus) =>
    {
        ServiceTelemetry.ThisIsAbout(order.Id);
        var (status, now) = (cancelledBecause is null ? Order.Confirmed : Order.Cancelled, clock.GetUtcNow());
        if (await OrderStore.SettleAsync(tx, order.Id, status, now, ct) is not { } version) return;
        await bus.PublishAsync(OrderChanged.From(order with { Status = status, Version = version }, now));
        if (cancelledBecause is not null) await bus.PublishAsync(new OrderCancelled(order.Id, order.CustomerId, cancelledBecause));
    }, ct);
}
