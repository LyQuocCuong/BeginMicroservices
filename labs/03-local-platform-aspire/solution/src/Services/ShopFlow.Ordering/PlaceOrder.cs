using System.Net;

namespace ShopFlow.Ordering;

public sealed record PlaceOrderRequest(string Sku, int Quantity);

public sealed class PlaceOrder(CatalogClient catalog, InventoryClient inventory, OrderStore orders)
{
    public async Task<IResult> HandleAsync(PlaceOrderRequest request, CancellationToken ct)
    {
        if (request.Quantity <= 0) return Results.Problem("Quantity must be positive", statusCode: 400);

        var price = await catalog.GetPriceAsync(request.Sku, ct);
        if (price is null) return Results.NotFound();

        var order = new Order(Guid.CreateVersion7(), request.Sku, request.Quantity, price.Value * request.Quantity);
        // A timeout here means "unknown", not "no": the stock may be taken without an order. Labs 07, 11 and 15 deal with that.
        if (!await inventory.ReserveAsync(order.Id, request.Sku, request.Quantity, ct))
            return Results.Problem("Out of stock", statusCode: 409);

        try
        {
            await orders.AddAsync(order, ct);
        }
        catch
        {
            // Best effort: when the release fails as well, the caller must still see why the ORDER failed.
            try { await inventory.ReleaseAsync(order.Id, CancellationToken.None); }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { }
            throw;
        }
        return Results.Created($"/orders/{order.Id}", order);
    }
}

public sealed class CatalogClient(HttpClient http)
{
    private sealed record ProductReply(decimal Price);   // only the field Ordering needs

    public async Task<decimal?> GetPriceAsync(string sku, CancellationToken ct)
    {
        using var response = await http.GetAsync($"/products/{Uri.EscapeDataString(sku)}", ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ProductReply>(ct))!.Price;
    }
}

public sealed class InventoryClient(HttpClient http)
{
    public async Task<bool> ReserveAsync(Guid orderId, string sku, int quantity, CancellationToken ct)
    {
        using var response = await http.PutAsJsonAsync($"/reservations/{orderId}", new { sku, quantity }, ct);
        if (response.StatusCode == HttpStatusCode.Conflict) return false;
        response.EnsureSuccessStatusCode();
        return true;
    }

    public async Task ReleaseAsync(Guid orderId, CancellationToken ct) =>
        (await http.DeleteAsync($"/reservations/{orderId}", ct)).Dispose();
}
