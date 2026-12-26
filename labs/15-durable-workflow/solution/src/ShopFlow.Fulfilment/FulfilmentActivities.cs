using Temporalio.Activities;
using Temporalio.Exceptions;

namespace ShopFlow.Fulfilment;

/// <summary>
/// The only place that touches the outside world. An activity runs AT LEAST once: the worker can die after the call and before the
/// result is stored. So every call carries a key that is the same in every attempt.
/// </summary>
public sealed class FulfilmentActivities(ShopClient shop)
{
    /// <summary>A "no" from the business. Temporal must not ask again: the answer will not change.</summary>
    private static ApplicationFailureException Refused(string reason) => new(reason, errorType: "Refused", nonRetryable: true);

    [Activity]
    public async Task ReserveStockAsync(string orderId, string sku, int quantity)
    {
        if (!await shop.ReserveAsync(orderId, sku, quantity, Ct)) throw Refused("Out of stock");
    }

    [Activity]
    public async Task CheckFraudAsync(string orderId)
    {
        if (!await shop.IsHonestAsync(orderId, Ct)) throw Refused("Fraud suspected");
    }

    [Activity]
    public async Task ChargeAsync(string orderId, decimal amount)
    {
        if (!await shop.ChargeAsync(orderId, amount, idempotencyKey: $"{orderId}/down-payment", Ct)) throw Refused("Card declined");
    }

    /// <summary>
    /// The carrier can take minutes. Without a heartbeat Temporal only learns that this worker is dead when StartToCloseTimeout ends.
    /// The heartbeat is also how a cancellation gets in here.
    /// </summary>
    [Activity]
    public async Task<string> BookShipmentAsync(string orderId)
    {
        await shop.BookAsync(orderId, Ct);
        while (true)
        {
            var shipment = await shop.ShipmentAsync(orderId, Ct);
            if (shipment.Status == "Refused") throw Refused("Carrier refused the address");
            if (shipment.Tracking is { } tracking) return tracking;
            ActivityExecutionContext.Current.Heartbeat();
            await Task.Delay(250, Ct);
        }
    }

    [Activity] public Task MailAsync(string orderId, string template) => shop.MailAsync($"{orderId}/{template}", orderId, template, Ct);

    // The undo of a step must also work when the step never happened.
    [Activity] public Task ReleaseStockAsync(string orderId) => shop.ReleaseAsync(orderId, Ct);
    [Activity] public Task RefundAsync(string orderId) => shop.RefundAsync(orderId, Ct);
    [Activity] public Task CancelShipmentAsync(string orderId) => shop.CancelShipmentAsync(orderId, Ct);

    private static CancellationToken Ct => ActivityExecutionContext.Current.CancellationToken;
}
