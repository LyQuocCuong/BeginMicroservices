namespace ShopFlow.Payment;

public enum ChargeOutcome { Charged, Declined, DifferentAmount }

public sealed record ChargeResult(ChargeOutcome Outcome, Payment? Payment = null);

public sealed class ChargePayment(PaymentStore payments, ProviderGate gate, ICardProvider provider, PaymentOptions options)
{
    /// <summary>
    /// Safe to repeat: one order is charged at most once, whether the caller asks again after an error, after a timeout,
    /// or while the first attempt is still running. The order id is the idempotency key, here AND at the bank.
    /// </summary>
    public async Task<ChargeResult> HandleAsync(Guid orderId, decimal amount, CancellationToken ct)
    {
        if (await payments.FindAsync(orderId, ct) is { } earlier)
            return new(earlier.Amount == amount ? ChargeOutcome.Charged : ChargeOutcome.DifferentAmount, earlier);

        ProviderAnswer answer;
        using (await gate.EnterAsync(ct))
        {
            // From here on the money may move. Giving up half-way would leave us not knowing, so the caller's token stops here.
            answer = await AskBankAsync(orderId, amount);
        }
        if (!answer.Approved) return new(ChargeOutcome.Declined);

        var payment = new Payment(orderId, amount, answer.Receipt!);
        await payments.AddAsync(payment, CancellationToken.None);
        return new(ChargeOutcome.Charged, payment);
    }

    private async Task<ProviderAnswer> AskBankAsync(Guid orderId, decimal amount)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await provider.ChargeAsync(orderId.ToString(), amount, CancellationToken.None);
            }
            // One attempt by default: Ordering is the only tier that retries (ADR-008). Break 1 sets this to 3.
            catch (ProviderException) when (attempt < options.ProviderAttempts)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(50 * attempt));
            }
        }
    }
}
