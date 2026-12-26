using System.Collections.Concurrent;

namespace ShopFlow.Ordering;

public sealed record PlaceOrder(string CustomerId, string Sku, int Quantity);
public sealed record Order(Guid Id, string CustomerId, string Sku, int Quantity, int Boxes, decimal Total, DateTimeOffset PlacedAt);

public sealed class OrderBook(CatalogClient catalog, OrderEvents events, TimeProvider clock)
{
    public const decimal FeePerBox = 15_000;
    private readonly ConcurrentQueue<string> outbox = new();

    /// <summary>Events that wait for the message broker. This lab has none: what is in the message matters here, not how it travels.</summary>
    public IEnumerable<string> Outbox => outbox;

    /// <returns>The order, or the reason why there is none.</returns>
    public async Task<(Order? Order, string? Refused)> PlaceAsync(PlaceOrder request, CancellationToken ct = default)
    {
        var product = await catalog.FindAsync(request.Sku, ct);
        if (product is null) return (null, $"Catalog does not know {request.Sku}.");
        if (product.Status != "ForSale") return (null, $"{request.Sku} is not for sale.");

        var boxes = (request.Quantity + product.UnitsPerBox - 1) / product.UnitsPerBox;
        var order = new Order(Guid.CreateVersion7(), request.CustomerId, request.Sku, request.Quantity, boxes,
            product.Price * request.Quantity + FeePerBox * boxes, clock.GetUtcNow());
        outbox.Enqueue(events.Write(OrderEvents.Placed(order)));
        return (order, null);
    }
}
