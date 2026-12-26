using System.Net;
using System.Net.Http.Json;

namespace ShopFlow.Fulfilment;

/// <summary>
/// The neighbours. A refusal ("no stock", "card declined") comes back as a value. An exception means: no answer, nobody knows
/// whether it happened.
/// </summary>
public sealed class ShopClient(HttpClient http)
{
    public async Task<bool> ReserveAsync(string orderId, string sku, int quantity, CancellationToken ct = default) =>
        await YesOrNoAsync(await http.PutAsJsonAsync($"/reservations/{orderId}", new { sku, quantity }, ct), HttpStatusCode.Conflict);

    public Task ReleaseAsync(string orderId, CancellationToken ct = default) => DoAsync(http.DeleteAsync($"/reservations/{orderId}", ct));

    public async Task<bool> ChargeAsync(string orderId, decimal amount, string? idempotencyKey, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/payments") { Content = JsonContent.Create(new { orderId, amount }) };
        if (idempotencyKey is not null) request.Headers.Add("Idempotency-Key", idempotencyKey);
        return await YesOrNoAsync(await http.SendAsync(request, ct), HttpStatusCode.PaymentRequired);
    }

    public Task RefundAsync(string orderId, CancellationToken ct = default) => DoAsync(http.PostAsJsonAsync("/refunds", new { orderId, amount = 0 }, ct));
    public Task BookAsync(string orderId, CancellationToken ct = default) => DoAsync(http.PutAsync($"/shipments/{orderId}", null, ct));
    public Task CancelShipmentAsync(string orderId, CancellationToken ct = default) => DoAsync(http.DeleteAsync($"/shipments/{orderId}", ct));
    public Task MailAsync(string key, string orderId, string template, CancellationToken ct = default) => DoAsync(http.PostAsJsonAsync("/mails", new { key, orderId, template }, ct));
    public Task<bool> IsHonestAsync(string orderId, CancellationToken ct = default) => http.GetFromJsonAsync<bool>($"/fraud/{orderId}", ct);

    public sealed record Shipment(string Status, string? Tracking);
    public async Task<Shipment> ShipmentAsync(string orderId, CancellationToken ct = default) => (await http.GetFromJsonAsync<Shipment>($"/shipments/{orderId}", ct))!;

    private static async Task DoAsync(Task<HttpResponseMessage> call) { using var response = await call; response.EnsureSuccessStatusCode(); }

    private static Task<bool> YesOrNoAsync(HttpResponseMessage response, HttpStatusCode no)
    {
        using (response)
        {
            if (response.StatusCode == no) return Task.FromResult(false);
            response.EnsureSuccessStatusCode();
            return Task.FromResult(true);
        }
    }
}
