using System.Net;
using Polly;
using Polly.Timeout;

namespace ShopFlow.Ordering;

/// <summary><c>Unknown</c> is not "no": after a timeout the money may have moved. Ask again with the same id, never assume.</summary>
public enum PaymentAnswer { Paid, Declined, Unknown }

public sealed class PaymentClient(HttpClient http, OrderingStats stats)
{
    public async Task<PaymentAnswer> ChargeAsync(Order order, CancellationToken ct)
    {
        try
        {
            using var response = await http.PutAsJsonAsync($"/payments/{order.Id}", new { amount = order.Total }, ct);
            if (response.IsSuccessStatusCode) return PaymentAnswer.Paid;
            return response.StatusCode == HttpStatusCode.PaymentRequired
                ? PaymentAnswer.Declined
                : Unknown($"HTTP {(int)response.StatusCode}");
        }
        // ExecutionRejectedException: the pipeline said no (timeout, open circuit, full bulkhead).
        catch (Exception ex) when (ex is HttpRequestException or ExecutionRejectedException
            || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            return Unknown(ex is TimeoutRejectedException ? "timeout" : ex.GetType().Name);
        }

        PaymentAnswer Unknown(string reason)
        {
            stats.OnUnknown(reason);
            return PaymentAnswer.Unknown;
        }
    }
}
