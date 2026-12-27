using System.Globalization;
using System.Text.Json.Serialization;
using ShopFlow.Catalog.Promotions;

namespace ShopFlow.Catalog;

public sealed record Product(string Sku, string Name, decimal Price, DateTimeOffset DealEndsAt);

/// <summary>What the product page shows, already written the way a customer in Vietnam reads it.</summary>
public sealed record ProductPage(string Sku, string Name, decimal Price, string PriceText, string DealEndsText);

public sealed class ProductPages(IPromotion promotion)
{
    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");
    private static readonly TimeZoneInfo Vietnam = TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh");

    private static readonly Dictionary<string, Product> All = new Product[]
    {
        new("PHONE-15", "Điện thoại X15", 29_990_000, new(2026, 12, 31, 17, 0, 0, TimeSpan.Zero)),
        new("CASE-01", "Ốp lưng trong suốt", 190_000, new(2026, 12, 31, 17, 0, 0, TimeSpan.Zero)),
        new("LAPTOP-7", "Laptop Pro 7", 42_500_000, new(2027, 1, 3, 13, 30, 0, TimeSpan.Zero)),
    }.ToDictionary(p => p.Sku);

    public ProductPage? Find(string sku)
    {
        if (!All.TryGetValue(sku, out var product)) return null;
        var price = promotion.Apply(product.Price);
        return new(product.Sku, product.Name, price,
            price.ToString("C0", Vietnamese),
            TimeZoneInfo.ConvertTime(product.DealEndsAt, Vietnam).ToString("HH:mm 'ngày' d/M/yyyy", Vietnamese));
    }
}

/// <summary>Where and how this process runs. The numbers of the lab come from here.</summary>
public sealed record About(string Os, string User, bool Jit, long StartedInMs, long MemoryMb);

[JsonSerializable(typeof(ProductPage))]
[JsonSerializable(typeof(About))]
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
internal sealed partial class CatalogJson : JsonSerializerContext;
