using ShopFlow.Catalog.Caching;

namespace ShopFlow.Catalog;

/// <summary>What browsers and the BFF see. The same for every customer, and that is why it may be cached. For money: <see cref="PriceService"/>.</summary>
public sealed class ProductPages(StalePages pages, ProductStore products, DatabaseGate gate)
{
    public const string ListTag = "products";
    public static string TagOf(string sku) => $"product:{sku}";

    public ValueTask<Product?> FindAsync(string sku, CancellationToken ct) => pages.GetAsync($"product:{sku}", TagOf(sku),
        token => gate.RunAsync(t => products.FindAsync(sku, t), token), ct);

    public async Task<IReadOnlyList<Product>> ListAsync(CancellationToken ct) => (await pages.GetAsync("products:all", ListTag,
        token => gate.RunAsync(async t => (ProductList?)new ProductList(await products.ListAsync(null, t)), token), ct))!.Items;

    /// <summary>
    /// Product by product, although one query could read them all: every order has another combination, but they share the products.
    /// One after the other, so that a long list never takes more than one place at the gate.
    /// </summary>
    public async Task<IReadOnlyList<Product>> ListAsync(IEnumerable<string> skus, CancellationToken ct)
    {
        var found = new List<Product>();
        foreach (var sku in skus.Distinct().Order(StringComparer.Ordinal))
            if (await FindAsync(sku, ct) is { } product) found.Add(product);
        return found;
    }
}
