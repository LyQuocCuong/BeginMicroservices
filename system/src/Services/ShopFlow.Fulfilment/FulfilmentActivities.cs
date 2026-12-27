using System.Net;
using System.Text.Json.Serialization;
using Temporalio.Activities;
using Temporalio.Exceptions;

namespace ShopFlow.Fulfilment;

/// <summary>
/// The only place that touches the outside world. An activity runs AT LEAST once: this process can die after the call and before the
/// result is stored. Both calls carry the order id, and both neighbours treat a second call as the first one.
/// </summary>
public sealed class FulfilmentActivities(PaymentClient payment, OrderingClient ordering, ILogger<FulfilmentActivities> log)
{
    /// <summary>A "no" from the business. Temporal must not ask again: the answer will not change.</summary>
    public const string Refused = "Refused";

    [Activity]
    public async Task ChargeDownPaymentAsync(Guid orderId, decimal amount)
    {
        if (!await payment.ChargeAsync(orderId, amount, Ct)) throw new ApplicationFailureException("card declined", Refused, nonRetryable: true);
    }

    /// <summary>After a declined card Ordering has often done this already, because Payment told it: harmless.</summary>
    [Activity]
    public async Task CancelOrderAsync(Guid orderId, string reason)
    {
        // Must not happen. The workflow then ends as "Failed", where somebody can find it, instead of asking for ever.
        if (!await ordering.CancelAsync(orderId, reason, Ct)) throw new ApplicationFailureException("The order is already confirmed", "TooLate", nonRetryable: true);
    }

    /// <summary>A line in the log. Staff has no mailbox in ShopFlow yet; Notification only writes to customers.</summary>
    [Activity]
    public Task RemindApproverAsync(Guid orderId)
    {
        log.LogWarning("Order {OrderId} still waits for approval of its instalments", orderId);
        return Task.CompletedTask;
    }

    private static CancellationToken Ct => ActivityExecutionContext.Current.CancellationToken;
}

/// <summary>An exception means: no answer, nobody knows whether it happened. Temporal asks again.</summary>
public sealed class PaymentClient(HttpClient http)
{
    /// <summary>Required: without it a renamed field would read as "card declined", after the bank has charged.</summary>
    private sealed record Payment([property: JsonRequired] bool Approved);

    public async Task<bool> ChargeAsync(Guid orderId, decimal amount, CancellationToken ct)
    {
        using var response = await http.PutAsJsonAsync($"/payments/{orderId}", new { amount }, ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<Payment>(ct))!.Approved;
    }
}

public sealed class OrderingClient(HttpClient http)
{
    /// <summary>False: too late, the order is confirmed.</summary>
    public async Task<bool> CancelAsync(Guid orderId, string reason, CancellationToken ct)
    {
        using var response = await http.PostAsJsonAsync($"/internal/orders/{orderId}/cancellation", new { reason }, ct);
        if (response.StatusCode == HttpStatusCode.Conflict) return false;
        response.EnsureSuccessStatusCode();
        return true;
    }
}
