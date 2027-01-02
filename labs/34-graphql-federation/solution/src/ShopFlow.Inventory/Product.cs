using ShopFlow.Subgraph;

namespace ShopFlow.Inventory;

/// <summary>Our part of Product. Name and price belong to Catalog, and we do not even know that they exist.</summary>
public sealed record Product(int Id)
{
    /// <summary>Nullable on purpose: when Inventory is down, the customer loses this number and not the page.</summary>
    public async Task<int?> GetAvailableAsync(IStockByProductDataLoader stock, CancellationToken ct) => (await stock.LoadAsync(Id, ct))?.Available;
}

[QueryType]
public static partial class ProductQueries
{
    // Only the gateway uses it, so customers do not see it. It believes every id, which is fine for a number that is null when the id is wrong.
    [Lookup, Internal]
    public static Product? GetProductById(int id) => new(id);
}

internal static class StockDataLoaders
{
    [DataLoader]
    public static async Task<IReadOnlyDictionary<int, Stock>> GetStockByProductAsync(IReadOnlyList<int> ids, Database db, CancellationToken ct) =>
        (await InventoryApp.StockOfAsync(ids, db, ct)).ToDictionary(stock => stock.ProductId);
}
