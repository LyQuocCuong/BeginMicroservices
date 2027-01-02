using HotChocolate.CostAnalysis.Types;
using ShopFlow.Subgraph;

namespace ShopFlow.Catalog;

[QueryType]
public static partial class ProductQueries
{
    /// <summary>The way into this service: the gateway comes here with an id that another service has given.</summary>
    [Lookup]
    // TODO Lab 34 (1): a page with 30 products comes here 30 times, and each time is one SELECT. Write a [DataLoader] that gets a list of ids.
    public static async Task<Product?> GetProductByIdAsync(int id, Database db, CancellationToken ct) => (await Products.ByIdsAsync([id], db, ct)).SingleOrDefault();

    // The gateway has to know how long the list can get before it asks: that is what the cost is made of.
    [ListSize(AssumedSize = Products.MaxPage, SlicingArguments = ["first"])]
    public static Task<List<Product>> GetProductsAsync(Database db, CancellationToken ct, string? category = null, int first = 20) =>
        Products.InCategoryAsync(category, Math.Clamp(first, 0, Products.MaxPage), db, ct);
}
