namespace ShopFlow.Checkout;

/// <summary>
/// TODO Lab 30 (1): Count what customers came for: a counter "checkout.payments" of a meter "ShopFlow.Checkout", with the tags "outcome"
/// ("paid" or "refused") and "card_check". HTTP does not know this: a refused card is a correct answer, so it is a 200.
/// Create the meter with the IMeterFactory from the services. Count a 0 for both outcomes when the service starts.
/// </summary>
public sealed class Payments
{
    public const string MeterName = "ShopFlow.Checkout";

    public void Count(string outcome, string cardCheck, long number = 1) { }
}

/// <summary>The bank says no to 8 of 100 payments: no money, card blocked. That is normal, and it is not our fault.</summary>
public sealed class Bank
{
    public async Task<bool> ChargeAsync(string card, decimal amount, CancellationToken ct)
    {
        await Task.Delay(15, ct);
        return Random.Shared.NextDouble() >= 0.08;
    }
}
