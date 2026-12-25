using ShopFlow.ReadModels;

namespace ShopFlow.Shop;

public sealed record OrderDto(string OrderId, string CustomerId, decimal Amount, DateTimeOffset PlacedAt, IReadOnlyList<OrderLineDto> Lines);
public sealed record OrderLineDto(string Sku, int Quantity, decimal Price);
public sealed record PaymentDto(string OrderId, string Method, DateTimeOffset PaidAt);
public sealed record ShipmentDto(string OrderId, string Carrier, string TrackingCode, DateTimeOffset ShippedAt);
public sealed record ProductDto(string Sku, string Name);
public sealed record CustomerDto(string Id, string Name, string Phone);
public sealed record Slice<T>(int Total, IReadOnlyList<T> Items);

/// <summary>
/// The memory of the five simulated services. In real life: five databases of five teams. The answers are instant;
/// the network and the work of a service are played by a delay (see Program.cs).
/// </summary>
public sealed class ShopData
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, SampleOrder> _orders = [];
    private readonly Dictionary<string, List<string>> _newestFirst = [];
    private readonly SampleOrder[] _shipped;
    private int _last;

    public ShopData(int orders)
    {
        foreach (var order in SampleOrders.Create(orders)) Add(order);
        _shipped = [.. _orders.Values.Where(o => o.ShippedAt is not null).OrderByDescending(o => o.ShippedAt)];
        _last = orders;
    }

    // ---- Ordering
    public IReadOnlyList<OrderDto> OrdersOf(string customerId, int take)
    {
        lock (_lock) return [.. _newestFirst.GetValueOrDefault(customerId, []).Take(take).Select(id => ToDto(_orders[id]))];
    }

    public IReadOnlyList<OrderDto> Orders(IEnumerable<string> ids) => [.. Find(ids).Select(ToDto)];

    // ---- Payment
    public IReadOnlyList<PaymentDto> Payments(IEnumerable<string> orderIds) =>
        [.. Find(orderIds).Where(o => o.PaidAt is not null).Select(o => new PaymentDto(o.OrderId, o.PaymentMethod!, o.PaidAt!.Value))];

    // ---- Fulfilment
    public IReadOnlyList<ShipmentDto> Shipments(IEnumerable<string> orderIds) => [.. Find(orderIds).Where(o => o.ShippedAt is not null).Select(ToShipment)];

    public Slice<ShipmentDto> ShipmentsBy(string carrier, int skip, int take)
    {
        var all = _shipped.Where(o => o.Carrier == carrier);
        return new Slice<ShipmentDto>(all.Count(), [.. all.Skip(skip).Take(take).Select(ToShipment)]);
    }

    // ---- Catalog
    public IReadOnlyList<ProductDto> Products(IEnumerable<string> skus) =>
        [.. SampleOrders.Products.Where(p => skus.Contains(p.Sku)).Select(p => new ProductDto(p.Sku, p.Name))];

    // ---- Ordering: write
    public SampleOrder Place(string customerId, string sku, int quantity)
    {
        var product = SampleOrders.Products.First(p => p.Sku == sku);
        // The suffix keeps ids unique after a restart: this memory is gone then, the events in Kafka are not.
        var order = new SampleOrder($"SO-{Interlocked.Increment(ref _last):D7}-{Guid.NewGuid().ToString("N")[..6]}", customerId, [new OrderLine(sku, product.Name, quantity, product.Price)],
            DateTimeOffset.UtcNow, null, null, null, null, null);
        Add(order);
        return order;
    }

    public SampleOrder? Change(string orderId, Func<SampleOrder, SampleOrder?> change)
    {
        lock (_lock) return _orders.TryGetValue(orderId, out var order) && change(order) is { } changed ? _orders[orderId] = changed : null;
    }

    private void Add(SampleOrder order)
    {
        lock (_lock)
        {
            _orders[order.OrderId] = order;
            if (!_newestFirst.TryGetValue(order.CustomerId, out var ids)) _newestFirst[order.CustomerId] = ids = [];
            ids.Insert(0, order.OrderId);
        }
    }

    private List<SampleOrder> Find(IEnumerable<string> ids)
    {
        lock (_lock) return [.. ids.Select(id => _orders.GetValueOrDefault(id)).OfType<SampleOrder>()];
    }

    private static OrderDto ToDto(SampleOrder o) =>
        new(o.OrderId, o.CustomerId, o.Amount, o.PlacedAt, [.. o.Lines.Select(l => new OrderLineDto(l.Sku, l.Quantity, l.Price))]);
    private static ShipmentDto ToShipment(SampleOrder o) => new(o.OrderId, o.Carrier!, o.TrackingCode!, o.ShippedAt!.Value);
}
