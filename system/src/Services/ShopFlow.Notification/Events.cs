using ShopFlow.ServiceDefaults.Telemetry;
using Wolverine.Attributes;

namespace ShopFlow.Notification;

// Copied from contracts/shopflow.asyncapi.yaml: only the fields Notification uses, the rest is ignored.

[MessageIdentity("com.shopflow.ordering.order-placed.v1")]
public sealed record OrderPlaced(Guid OrderId, string CustomerId, decimal Total, string Currency);

[MessageIdentity("com.shopflow.ordering.order-cancelled.v1")]
public sealed record OrderCancelled(Guid OrderId, string CustomerId, string Reason);

/// <summary>Events of one order can arrive in any order and more than once: each kind of message stands on its own.</summary>
public sealed class OrderEventsHandler(NotificationStore notifications, ILogger<OrderEventsHandler> log)
{
    public Task Handle(OrderPlaced placed, CancellationToken ct) => SendAsync(
        new(placed.OrderId, "placed", placed.CustomerId, $"We got your order: {placed.Total} {placed.Currency}"), ct);

    public Task Handle(OrderCancelled cancelled, CancellationToken ct) => SendAsync(
        new(cancelled.OrderId, "cancelled", cancelled.CustomerId, $"Your order was cancelled: {cancelled.Reason}"), ct);

    private async Task SendAsync(Notification message, CancellationToken ct)
    {
        ServiceTelemetry.ThisIsAbout(message.OrderId);
        if (await notifications.SendOnceAsync(message, ct))
            log.LogInformation("Sent '{Kind}' for order {OrderId}", message.Kind, message.OrderId);
    }
}
