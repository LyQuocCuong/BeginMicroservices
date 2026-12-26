using Wolverine.Attributes;

namespace ShopFlow.Inventory;

// Copied from contracts/shopflow.asyncapi.yaml: only the fields Inventory uses, the rest is ignored.

[MessageIdentity("com.shopflow.ordering.order-cancelled.v1")]
public sealed record OrderCancelled(Guid OrderId);

public sealed class OrderCancelledHandler(StockStore stock)
{
    public Task Handle(OrderCancelled cancelled, CancellationToken ct) => stock.ReleaseAsync(cancelled.OrderId, ct);
}
