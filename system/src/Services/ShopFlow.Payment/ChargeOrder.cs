using ShopFlow.Messaging;
using ShopFlow.ServiceDefaults.Telemetry;

namespace ShopFlow.Payment;

public sealed record ChargeRequest(decimal Amount);

/// <summary>
/// One order is charged at most once, however often and by whomever we are asked: the order id is the key here AND at the bank.
/// </summary>
public sealed class ChargeOrder(PaymentStore payments, CardGate cards, Outbox outbox)
{
    public async Task<Payment> HandleAsync(Guid orderId, decimal amount, CancellationToken ct)
    {
        ServiceTelemetry.ThisIsAbout(orderId);
        if (await payments.FindAsync(orderId, ct) is { } earlier) return earlier;   // settled, and the answer was published with it

        // Outside any transaction: a slow bank must not hold database connections.
        var answer = await cards.ChargeAsync(orderId.ToString(), amount, ct);

        await outbox.CommitAsync(async (tx, bus) =>
        {
            if (await PaymentStore.InsertAsync(tx, new Payment(orderId, amount, answer.Approved, answer.Receipt), ct))
                await bus.PublishAsync(new PaymentSettled(orderId, answer.Approved, answer.Approved ? null : "card declined"));
        }, ct);
        return (await payments.FindAsync(orderId, ct))!;   // ours, or the one of a request that ran at the same time
    }
}
