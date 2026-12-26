using ShopFlow.Messaging;
using Wolverine.Attributes;

namespace ShopFlow.Payment;

// Copied from contracts/shopflow.asyncapi.yaml: only the fields Payment uses, the rest is ignored.

[MessageIdentity("com.shopflow.ordering.order-placed.v1")]
public sealed record OrderPlaced(Guid OrderId, decimal Total, int InstallmentMonths = 0);

/// <summary>Published. Owned by Payment.</summary>
[MessageIdentity("com.shopflow.payment.payment-settled.v1")]
public sealed record PaymentSettled(Guid OrderId, bool Approved, string? Reason);

/// <summary>Paid at once: the whole amount. In instalments: Fulfilment asks for the down payment, after a person has said yes.</summary>
public sealed class OrderPlacedHandler(ChargeOrder charge)
{
    public Task Handle(OrderPlaced order, CancellationToken ct) =>
        order.InstallmentMonths > 0 ? Task.CompletedTask : charge.HandleAsync(order.OrderId, order.Total, ct);
}
