using ShopFlow.Catalog.Caching;

namespace ShopFlow.Catalog;

/// <summary>What customers look at. Pages come from the cache; anything about ONE customer does not.</summary>
public sealed class Storefront(IPageCache cache, CatalogDatabase database, DatabaseGate gate)
{
    public static string ProductTag(int id) => $"product:{id}";
    public static string CategoryTag(int category) => $"category:{category}";

    public ValueTask<ProductPage?> GetProductAsync(int id, CancellationToken ct) =>
        cache.GetAsync($"product:{id}", ProductTag(id), token => gate.RunAsync(t => database.LoadProductAsync(id, t), token), ct);

    public ValueTask<CategoryPage?> GetCategoryAsync(int category, int page, CancellationToken ct) =>
        cache.GetAsync($"category:{category}:page:{page}", CategoryTag(category),
            token => gate.RunAsync(t => database.LoadCategoryAsync(category, page, t), token), ct);

    /// <summary>The shared page from the cache, the customer's own price from the database: nothing personal ever gets a shared key.</summary>
    public async Task<CustomerView?> GetForCustomerAsync(int id, int customerId, CancellationToken ct)
    {
        if (await GetProductAsync(id, ct) is not { } product) return null;
        return new CustomerView(product, await database.PriceForAsync(id, customerId, ct) ?? product.Price);
    }
}
