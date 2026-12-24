using System.Net;
using ShopFlow.Shop;

namespace ShopFlow.Host;

// Each client turns HTTP back into the module's own language. Two kinds of "no" must never be mixed up:
//   - the service ANSWERED "no" (404, 409, 402)      → a business result
//   - the service did not answer properly (5xx, timeout, connection refused) → an exception

public sealed class HttpCatalog(HttpClient http) : ICatalog
{
    public async Task<decimal?> GetPriceAsync(string sku, CancellationToken ct)
    {
        using var response = await http.GetAsync($"/prices/{Uri.EscapeDataString(sku)}", ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<PriceReply>(ct))!.Price;
    }
}

public sealed class HttpInventory(HttpClient http) : IInventory
{
    public async Task<bool> ReserveAsync(string sku, int quantity, CancellationToken ct)
    {
        // TODO Lab 00 (1): POST /reservations with a StockCommand. 409 = "not enough stock" (a business answer → false);
        // any other failure is an exception. HttpPayments below is a worked example.
        await Task.CompletedTask;
        throw new NotImplementedException("TODO Lab 00 (1)");
    }

    public async Task ReleaseAsync(string sku, int quantity, CancellationToken ct)
    {
        using var response = await http.PostAsJsonAsync("/releases", new StockCommand(sku, quantity), ct);
        response.EnsureSuccessStatusCode();
    }

    public async Task<int> GetAvailableAsync(string sku, CancellationToken ct) =>
        (await http.GetFromJsonAsync<StockReply>($"/stock/{Uri.EscapeDataString(sku)}", ct))!.Available;
}

public sealed class HttpPayments(HttpClient http) : IPayments
{
    public async Task<bool> ChargeAsync(Guid orderId, decimal amount, CancellationToken ct)
    {
        using var response = await http.PostAsJsonAsync("/charges", new ChargeCommand(orderId, amount), ct);
        if (response.StatusCode == HttpStatusCode.PaymentRequired) return false;
        response.EnsureSuccessStatusCode();
        return true;
    }
}
