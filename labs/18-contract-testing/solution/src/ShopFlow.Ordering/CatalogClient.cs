using System.Net;

namespace ShopFlow.Ordering;

/// <summary>The part of a product that Ordering uses. Catalog sends more, and Ordering does not care.</summary>
public sealed record ProductInfo(string Sku, decimal Price, int UnitsPerBox, string Status);

public sealed class CatalogClient(HttpClient http)
{
    /// <returns>null when Catalog does not know this product.</returns>
    public async Task<ProductInfo?> FindAsync(string sku, CancellationToken ct = default)
    {
        using var response = await http.GetAsync($"/products/{Uri.EscapeDataString(sku)}", ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        return await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<ProductInfo>(ct);
    }
}
