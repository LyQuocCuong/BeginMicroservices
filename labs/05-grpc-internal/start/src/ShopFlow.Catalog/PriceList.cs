namespace ShopFlow.Catalog;

public sealed record ProductPrice(string Sku, long Cents, string Currency);

/// <summary>Stands in for the price table. In memory, so that the lab measures the transport; it counts how often it is asked.</summary>
public sealed class PriceList
{
    private readonly Dictionary<string, ProductPrice> _prices =
        Enumerable.Range(1, 1000).Select(i => new ProductPrice($"SKU-{i:D6}", 499 + i * 137 % 90_000, "USD")).ToDictionary(p => p.Sku);
    private int _queries;

    /// <summary>What would be the number of SQL queries with a real database.</summary>
    public int Queries => Volatile.Read(ref _queries);

    /// <summary>WHERE sku = @sku</summary>
    public ProductPrice? Find(string sku)
    {
        Interlocked.Increment(ref _queries);
        return _prices.GetValueOrDefault(sku);
    }

    /// <summary>WHERE sku = ANY(@skus): one query, however many SKUs. Unknown SKUs are simply not in the result.</summary>
    public IReadOnlyList<ProductPrice> FindMany(IEnumerable<string> skus)
    {
        Interlocked.Increment(ref _queries);
        return [.. skus.Distinct().Select(_prices.GetValueOrDefault).OfType<ProductPrice>()];
    }
}
