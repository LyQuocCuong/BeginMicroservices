using Polly;

namespace ShopFlow.Ordering;

public sealed record PlaceOrder(string Customer, string Card, decimal Amount);

/// <summary>Plain HTTP, and nothing about certificates. That is the point of this lab.</summary>
public sealed class PaymentClient(HttpClient http)
{
    public async Task<bool> ChargeAsync(Guid order, PlaceOrder request, CancellationToken ct)
    {
        try
        {
            // PUT with the id of the order: asking twice charges once.
            using var answer = await http.PutAsJsonAsync($"/charges/{order}", new { request.Customer, request.Card, request.Amount }, ct);
            return answer.IsSuccessStatusCode;
        }
        catch (Exception problem) when (problem is HttpRequestException or ExecutionRejectedException) { return false; }
    }
}
