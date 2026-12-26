using System.Net;

namespace ShopFlow.Web.Bff;

// The BFF declares only the fields its page needs. It shares no contract assembly with the services.
public sealed record OrderDto(Guid Id, string Status, decimal Total, DateTimeOffset PlacedAt, IReadOnlyList<OrderLineDto> Lines);
public sealed record OrderLineDto(string Sku, int Quantity, decimal UnitPrice);
public sealed record ProductDto(string Sku, string Name);
public sealed record StockDto(string Sku, int Available);

public sealed record HistoryDto(bool Behind, IReadOnlyList<HistoryOrderDto> Orders);
public sealed record HistoryOrderDto(Guid OrderId, string Status, decimal Total, DateTimeOffset PlacedAt, IReadOnlyList<OrderLineDto> Lines);

public sealed class OrderingClient(HttpClient http)
{
    /// <returns>null when Ordering says there is no such order. A failure is an exception, never null.</returns>
    public async Task<OrderDto?> FindAsync(Guid id, CancellationToken ct)
    {
        using var response = await http.GetAsync($"/orders/{id}", ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<OrderDto>(ct);
    }
}

public sealed class CatalogClient(HttpClient http)
{
    public async Task<IReadOnlyList<ProductDto>> GetAsync(string skus, CancellationToken ct) =>
        (await http.GetFromJsonAsync<ProductDto[]>($"/products?skus={skus}", ct))!;
}

public sealed class OrderHistoryClient(HttpClient http)
{
    /// <param name="orderId">An order that must be in the answer, in at least this version: the one the customer has just placed.</param>
    public async Task<HistoryDto> GetAsync(string customerId, Guid? orderId, int? version, CancellationToken ct) =>
        (await http.GetFromJsonAsync<HistoryDto>(
            $"/customers/{Uri.EscapeDataString(customerId)}/orders" + (orderId is { } id ? $"?orderId={id}&version={version ?? 1}" : ""), ct))!;
}

public sealed class InventoryClient(HttpClient http)
{
    public async Task<IReadOnlyList<StockDto>> GetAsync(string skus, CancellationToken ct) =>
        (await http.GetFromJsonAsync<StockDto[]>($"/stock?skus={skus}", ct))!;
}
