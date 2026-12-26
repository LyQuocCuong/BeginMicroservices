using Temporalio.Activities;
using Temporalio.Exceptions;

namespace ShopFlow.Fulfilment;

/// <summary>
/// The only place that touches the outside world. An activity runs AT LEAST once: the worker can die after the call and before the
/// result is stored. So every call carries a key that is the same in every attempt.
/// </summary>
public sealed class FulfilmentActivities(ShopClient shop)
{
    // TODO Lab 15 (1): two mistakes in the activities below.
    //   a) ChargeAsync sends no idempotency key, so a second attempt charges the card again. Which value is the same in every attempt?
    //   b) InvalidOperationException is retried for ever, but "declined" stays "declined". Throw an ApplicationFailureException with
    //      the same message, errorType "Refused" (the workflow looks for that word) and nonRetryable, in all three places.
    //      BookShipmentAsync needs it too, in TODO 2.

    [Activity]
    public async Task ReserveStockAsync(string orderId, string sku, int quantity)
    {
        if (!await shop.ReserveAsync(orderId, sku, quantity, Ct)) throw new InvalidOperationException("Out of stock");
    }

    [Activity]
    public async Task CheckFraudAsync(string orderId)
    {
        if (!await shop.IsHonestAsync(orderId, Ct)) throw new InvalidOperationException("Fraud suspected");
    }

    [Activity]
    public async Task ChargeAsync(string orderId, decimal amount)
    {
        if (!await shop.ChargeAsync(orderId, amount, idempotencyKey: null, Ct)) throw new InvalidOperationException("Card declined");
    }

    // TODO Lab 15 (2): the carrier can take minutes.
    //   - book once, then ask shop.ShipmentAsync again and again (every 250 ms) until there is a tracking code
    //   - status "Refused": stop with "Carrier refused the address", like the refusals of TODO 1
    //   - in every round tell Temporal that this worker is alive (ActivityExecutionContext.Current) and use Ct everywhere,
    //     otherwise a cancellation never gets in here
    [Activity]
    public async Task<string> BookShipmentAsync(string orderId)
    {
        await Task.CompletedTask;
        throw new NotImplementedException("TODO Lab 15 (2)");
    }

    [Activity] public Task MailAsync(string orderId, string template) => shop.MailAsync($"{orderId}/{template}", orderId, template, Ct);

    // The undo of a step must also work when the step never happened.
    [Activity] public Task ReleaseStockAsync(string orderId) => shop.ReleaseAsync(orderId, Ct);
    [Activity] public Task RefundAsync(string orderId) => shop.RefundAsync(orderId, Ct);
    [Activity] public Task CancelShipmentAsync(string orderId) => shop.CancelShipmentAsync(orderId, Ct);

    private static CancellationToken Ct => ActivityExecutionContext.Current.CancellationToken;
}
