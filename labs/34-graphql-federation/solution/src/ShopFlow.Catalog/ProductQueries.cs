using HotChocolate.CostAnalysis.Types;
using ShopFlow.Subgraph;

namespace ShopFlow.Catalog;

[QueryType]
public static partial class ProductQueries
{
    /// <summary>The way into this service: the gateway comes here with an id that another service has given.</summary>
    [Lookup]
    public static Task<Product?> GetProductByIdAsync(int id, IProductByIdDataLoader products, CancellationToken ct) => products.LoadAsync(id, ct);

    // The gateway has to know how long the list can get before it asks: that is what the cost is made of.
    [ListSize(AssumedSize = Products.MaxPage, SlicingArguments = ["first"])]
    public static Task<List<Product>> GetProductsAsync(Database db, CancellationToken ct, string? category = null, int first = 20) =>
        Products.InCategoryAsync(category, Math.Clamp(first, 0, Products.MaxPage), db, ct);
}

internal static class ProductDataLoaders
{
    /// <summary>Collects every id that the running request asks for, and goes to the database once.</summary>
    [DataLoader]
    public static async Task<IReadOnlyDictionary<int, Product>> GetProductByIdAsync(IReadOnlyList<int> ids, Database db, CancellationToken ct) =>
        (await Products.ByIdsAsync(ids, db, ct)).ToDictionary(product => product.Id);
}
