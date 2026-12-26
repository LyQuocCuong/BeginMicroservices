using ShopFlow.Catalog.Caching;

namespace ShopFlow.Catalog;

/// <summary>What customers look at. Pages come from the cache.</summary>
public sealed class Storefront(IPageCache cache, CatalogDatabase database, DatabaseGate gate)
{
    public static string ProductTag(int id) => $"product:{id}";
    public static string CategoryTag(int category) => $"category:{category}";

    public ValueTask<ProductPage?> GetProductAsync(int id, CancellationToken ct) =>
        cache.GetAsync($"product:{id}", ProductTag(id), token => gate.RunAsync(t => database.LoadProductAsync(id, t), token), ct);

    public ValueTask<CategoryPage?> GetCategoryAsync(int category, int page, CancellationToken ct) =>
        cache.GetAsync($"category:{category}:page:{page}", CategoryTag(category),
            token => gate.RunAsync(t => database.LoadCategoryAsync(category, page, t), token), ct);

    // TODO Lab 13 (4a): this caches the price of whoever comes first and shows it to everybody. The page is shared, the price is not:
    //   take the page from GetProductAsync and ask the database for the price of THIS customer, every time.
    public async Task<CustomerView?> GetForCustomerAsync(int id, int customerId, CancellationToken ct)
    {
        return await cache.GetAsync($"product:{id}:view", ProductTag(id), async token =>
        {
            if (await gate.RunAsync(t => database.LoadProductAsync(id, t), token) is not { } product) return null;
            return new CustomerView(product, await database.PriceForAsync(id, customerId, token) ?? product.Price);
        }, ct);
    }
}
