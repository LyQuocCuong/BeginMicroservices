using HotChocolate.CostAnalysis.Types;
using ShopFlow.Subgraph;

namespace ShopFlow.Ordering;

[QueryType]
public static partial class OrderQueries
{
    [ListSize(AssumedSize = Orders.MaxPage, SlicingArguments = ["first"])]
    public static async Task<List<Order>> GetMyOrdersAsync(Customer customer, Database db, CancellationToken ct, int first = 10) =>
        customer.Id is { } id ? await Orders.OfCustomerAsync(id, Math.Clamp(first, 0, Orders.MaxPage), db, ct) : [];

    /// <summary>
    /// An order can be reached on more than one path, so the check is here, at the data, and not at the gateway.
    /// The order of somebody else does not exist for you.
    /// </summary>
    [Lookup]
    public static async Task<Order?> GetOrderByIdAsync(int id, Customer customer, IOrderByIdDataLoader orders, CancellationToken ct) =>
        await orders.LoadAsync(id, ct) is { } order && order.CustomerId == customer.Id ? order : null;
}

[ObjectType<Order>]
public static partial class OrderNode
{
    [ListSize(AssumedSize = 5)]
    public static async Task<IEnumerable<OrderLine>> GetLinesAsync([Parent] Order order, ILinesByOrderDataLoader lines, CancellationToken ct) =>
        await lines.LoadAsync(order.Id, ct) ?? [];
}

[ObjectType<OrderLine>]
public static partial class OrderLineNode
{
    /// <summary>
    /// "This is product 42." We know no more than that, and we call nobody: the gateway gets the rest from the service that owns it.
    /// Nullable, because that service can be down.
    /// </summary>
    [BindMember(nameof(OrderLine.ProductId))]
    public static Product? GetProduct([Parent] OrderLine line) => new(line.ProductId);
}

/// <summary>Our part of Product.</summary>
public sealed record Product(int Id)
{
    [ListSize(AssumedSize = MaxTogether, SlicingArguments = ["first"])]
    public async Task<IEnumerable<Product>> GetBoughtTogetherAsync(ITogetherByProductDataLoader together, CancellationToken ct, int first = 5) =>
        (await together.LoadAsync(Id, ct) ?? []).Take(Math.Clamp(first, 0, MaxTogether)).Select(id => new Product(id));

    public const int MaxTogether = 10;
}

[QueryType]
public static partial class ProductQueries
{
    [Lookup, Internal]
    public static Product? GetProductById(int id) => new(id);
}

internal static class OrderDataLoaders
{
    [DataLoader]
    public static async Task<IReadOnlyDictionary<int, Order>> GetOrderByIdAsync(IReadOnlyList<int> ids, Database db, CancellationToken ct) =>
        (await Orders.ByIdsAsync(ids, db, ct)).ToDictionary(order => order.Id);

    [DataLoader]
    public static async Task<ILookup<int, OrderLine>> GetLinesByOrderAsync(IReadOnlyList<int> orders, Database db, CancellationToken ct) =>
        (await Orders.LinesAsync(orders, db, ct)).ToLookup(line => line.OrderId);

    [DataLoader]
    public static async Task<ILookup<int, int>> GetTogetherByProductAsync(IReadOnlyList<int> products, Database db, CancellationToken ct) =>
        (await Orders.BoughtTogetherAsync(products, db, ct)).ToLookup(pair => pair.Product, pair => pair.Other);
}
