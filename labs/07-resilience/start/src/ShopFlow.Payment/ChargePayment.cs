namespace ShopFlow.Payment;

public enum ChargeOutcome { Charged, Declined, DifferentAmount }

public sealed record ChargeResult(ChargeOutcome Outcome, Payment? Payment = null);

public sealed class ChargePayment(PaymentStore payments, ProviderGate gate, ICardProvider provider, PaymentOptions options)
{
    /// <summary>Charges the card and remembers the receipt.</summary>
    public async Task<ChargeResult> HandleAsync(Guid orderId, decimal amount, CancellationToken ct)
    {
        // TODO Lab 07 (5): make this safe to repeat. An order that is already in the database must not reach the bank again:
        //   same amount = the earlier receipt, another amount = ChargeOutcome.DifferentAmount.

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
                // TODO Lab 07 (5): two attempts can both pass the check above. The bank charges once per KEY; which key is the same for both?
                return await provider.ChargeAsync(Guid.NewGuid().ToString(), amount, CancellationToken.None);
            }
            // One attempt by default: Ordering is the only tier that retries (ADR-008). Break 1 sets this to 3.
            catch (ProviderException) when (attempt < options.ProviderAttempts)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(50 * attempt));
            }
        }
    }
}
