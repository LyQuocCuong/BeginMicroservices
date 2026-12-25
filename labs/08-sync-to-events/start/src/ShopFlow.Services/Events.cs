using Wolverine.Attributes;

namespace ShopFlow.Services;

// What THESE services read and write, declared by themselves from the AsyncAPI document. Same "type", no shared assembly:
// a subscriber lists only the fields it uses and ignores the rest (tolerant reader).

[MessageIdentity("com.shopflow.ordering.order-placed.v1")]
public sealed record OrderPlaced(Guid OrderId, string CustomerId, DateTimeOffset PlacedAt, decimal Total, IReadOnlyList<PlacedLine> Lines);
public sealed record PlacedLine(string Sku, int Quantity, decimal UnitPrice);

[MessageIdentity("com.shopflow.ordering.order-placed-thin.v1")]
public sealed record OrderPlacedThin(Guid OrderId);

[MessageIdentity("com.shopflow.ordering.order-cancelled.v1")]
public sealed record OrderCancelled(Guid OrderId);

[MessageIdentity("com.shopflow.payment.payment-settled.v1")]
public sealed record PaymentSettled(Guid OrderId, bool Approved, string? Reason);

[MessageIdentity("com.shopflow.catalog.price-changed.v1")]
public sealed record PriceChanged(string Sku, decimal Amount, long Version, DateTimeOffset ChangedAt);

[MessageIdentity("com.shopflow.catalog.price-feed-heartbeat.v1")]
public sealed record PriceFeedHeartbeat(DateTimeOffset AsOf);
