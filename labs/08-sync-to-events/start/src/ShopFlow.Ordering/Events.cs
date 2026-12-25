using Wolverine.Attributes;

namespace ShopFlow.Ordering;

// The contract is contracts/ordering.asyncapi.yaml, not this file. Other services do not reference this assembly.
// MessageIdentity is the CloudEvents "type"; it carries the major version.

/// <summary>Published. A FAT event: it says everything a subscriber needs about the order, as it was at that moment.</summary>
[MessageIdentity("com.shopflow.ordering.order-placed.v1")]
public sealed record OrderPlaced(Guid OrderId, string CustomerId, DateTimeOffset PlacedAt, string Currency, decimal Total, IReadOnlyList<OrderLine> Lines)
{
    public static OrderPlaced From(Order order) => new(order.Id, order.CustomerId, order.PlacedAt, "USD", order.Total, order.Lines);
}

/// <summary>Published only with Lab:ThinEvents=true (Break &amp; Fix): every subscriber has to call GET /orders/{id}.</summary>
[MessageIdentity("com.shopflow.ordering.order-placed-thin.v1")]
public sealed record OrderPlacedThin(Guid OrderId);

[MessageIdentity("com.shopflow.ordering.order-cancelled.v1")]
public sealed record OrderCancelled(Guid OrderId, string Reason);

/// <summary>Received from Payment.</summary>
[MessageIdentity("com.shopflow.payment.payment-settled.v1")]
public sealed record PaymentSettled(Guid OrderId, bool Approved, string? Reason);

/// <summary>Received from Catalog. Version grows by one with every change of that product's price.</summary>
[MessageIdentity("com.shopflow.catalog.price-changed.v1")]
public sealed record PriceChanged(string Sku, decimal Amount, long Version, DateTimeOffset ChangedAt);

/// <summary>Received from Catalog every few seconds: "you have heard everything up to AsOf".</summary>
[MessageIdentity("com.shopflow.catalog.price-feed-heartbeat.v1")]
public sealed record PriceFeedHeartbeat(DateTimeOffset AsOf);
