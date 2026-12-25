using System.Net;

namespace ShopFlow.Web.Bff;

// The BFF declares only the fields its page needs. It shares no contract assembly with the services.
public sealed record OrderDto(int Id, string Status, IReadOnlyList<OrderLineDto> Lines, decimal Total, decimal ShippingFee);
public sealed record OrderLineDto(string Sku, int Quantity, decimal UnitPrice);
public sealed record ProductDto(string Sku, string Name, string ImageUrl);
public sealed record ShipmentDto(string Carrier, string TrackingCode, string Status);

public sealed class OrderingClient(HttpClient http)
{
    public Task<OrderDto?> FindAsync(int id, CancellationToken ct) => http.GetOrNullAsync<OrderDto>($"/orders/{id}", ct);
}

public sealed class CatalogClient(HttpClient http)
{
    public async Task<IReadOnlyList<ProductDto>?> GetAsync(IEnumerable<string> skus, CancellationToken ct) =>
        await http.GetFromJsonAsync<ProductDto[]>($"/products?skus={string.Join(',', skus)}", ct);
}

public sealed class ShippingClient(HttpClient http)
{
    /// <returns>null when Shipping says there is no shipment yet. A failure is an exception, never null.</returns>
    public Task<ShipmentDto?> FindAsync(int orderId, CancellationToken ct) => http.GetOrNullAsync<ShipmentDto>($"/shipments/{orderId}", ct);
}

internal static class HttpClientExtensions
{
    public static async Task<T?> GetOrNullAsync<T>(this HttpClient http, string path, CancellationToken ct) where T : class
    {
        using var response = await http.GetAsync(path, ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>(ct);
    }
}
