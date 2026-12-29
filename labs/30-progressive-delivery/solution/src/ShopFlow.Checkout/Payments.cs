using System.Diagnostics.Metrics;

namespace ShopFlow.Checkout;

/// <summary>
/// Counts what customers came for: paid or not paid. HTTP does not know this. A refused card is a correct answer, so it is a 200.
/// </summary>
public sealed class Payments
{
    public const string MeterName = "ShopFlow.Checkout";
    private readonly Counter<long> counter;

    public Payments(IMeterFactory meters)
    {
        counter = meters.Create(MeterName).CreateCounter<long>("checkout.payments");
        foreach (var outcome in new[] { "paid", "refused" }) Count(outcome, "current", 0);      // "never happened" is a 0, not a gap
    }

    public void Count(string outcome, string cardCheck, long number = 1) =>
        counter.Add(number, new("outcome", outcome), new("card_check", cardCheck));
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
