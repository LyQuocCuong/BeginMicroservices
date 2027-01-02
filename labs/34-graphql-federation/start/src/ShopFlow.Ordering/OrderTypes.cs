using HotChocolate.CostAnalysis.Types;
using ShopFlow.Subgraph;

namespace ShopFlow.Ordering;

[QueryType]
public static partial class OrderQueries
{
    [ListSize(AssumedSize = Orders.MaxPage, SlicingArguments = ["first"])]
    public static async Task<List<Order>> GetMyOrdersAsync(Customer customer, Database db, CancellationToken ct, int first = 10) =>
        customer.Id is { } id ? await Orders.OfCustomerAsync(id, Math.Clamp(first, 0, Orders.MaxPage), db, ct) : [];

    // TODO Lab 34 (4): "orderById(id: 2)" gives the order of somebody else. Where does the check belong?
    [Lookup]
    public static async Task<Order?> GetOrderByIdAsync(int id, IOrderByIdDataLoader orders, CancellationToken ct) => await orders.LoadAsync(id, ct);
}

[ObjectType<Order>]
public static partial class OrderNode
{
    public static async Task<IEnumerable<OrderLine>> GetLinesAsync([Parent] Order order, ILinesByOrderDataLoader lines, CancellationToken ct) =>
        await lines.LoadAsync(order.Id, ct) ?? [];
}

[ObjectType<OrderLine>]
public static partial class OrderLineNode
{
    /// <summary>"This is product 42." We know no more than that, and we call nobody: the gateway gets the rest from the service that owns it.</summary>
    // TODO Lab 34 (3): stop Catalog and open the order page. Why is the whole page gone, and not only the names? One character.
    [BindMember(nameof(OrderLine.ProductId))]
    public static Product GetProduct([Parent] OrderLine line) => new(line.ProductId);
}

/// <summary>Our part of Product.</summary>
public sealed record Product(int Id)
{
    // TODO Lab 34 (6): the gateway cannot know how long this list gets. Same for Order.lines.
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
