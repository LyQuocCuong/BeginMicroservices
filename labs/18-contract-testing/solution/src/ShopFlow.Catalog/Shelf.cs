using System.Collections.Concurrent;

namespace ShopFlow.Catalog;

/// <param name="Status">ForSale or Discontinued.</param>
public sealed record Product(string Sku, string Name, string Barcode, decimal Price, int UnitsPerBox, string Status);

/// <summary>What Catalog sells. Kept in memory: this lab is about what goes over the wire.</summary>
public sealed class Shelf
{
    private readonly ConcurrentDictionary<string, Product> products = new();

    public Shelf()
    {
        Put(new("TEA-01", "Oolong tea 500 g", "8931234500017", 185_000, 12, "ForSale"));
        Put(new("CUP-07", "Ceramic cup", "8931234500079", 65_000, 24, "ForSale"));
        Put(new("POT-03", "Clay pot", "8931234500031", 420_000, 4, "Discontinued"));
    }

    public void Put(Product product) => products[product.Sku] = product;
    public void Remove(string sku) => products.TryRemove(sku, out _);
    public Product? Find(string sku) => products.GetValueOrDefault(sku);
}
