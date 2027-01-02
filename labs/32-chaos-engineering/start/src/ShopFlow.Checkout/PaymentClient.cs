using Polly;
using Polly.Timeout;

namespace ShopFlow.Checkout;

public sealed class PaymentClient(HttpClient http)
{
    /// <summary>How long a customer waits for Payment.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    /// <summary>True: charged. False: not charged, or nobody knows. Asking again with the same id is safe.</summary>
    public async Task<bool> ChargeAsync(Guid order, string card, decimal amount, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Put, $"/charges/{order}") { Content = JsonContent.Create(new { card, amount }) };
            // TODO Lab 32 (5): experiment 6. Two machines never agree on what time it is. Send "X-Timeout-Ms" instead, here and in Payment.
            request.Headers.Add("X-Deadline", DateTimeOffset.UtcNow.Add(Patience).ToString("O"));
            using var answer = await http.SendAsync(request, ct);
            return answer.IsSuccessStatusCode;
        }
        catch (Exception problem) when (problem is HttpRequestException or ExecutionRejectedException or TaskCanceledException) { return false; }
    }
}

// TODO Lab 32 (4): a BackgroundService "CollectLater": every second it takes the unpaid orders that are older than 3 seconds
//                  (IOrderStore.UnpaidAsync), charges them with the same id, and calls PaidAsync. Register it in Program.cs.
