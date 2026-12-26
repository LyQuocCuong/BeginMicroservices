using System.Collections.Concurrent;

namespace ShopFlow.Payment;

/// <param name="RefundedBy">The user who wanted it, and the service that asked for it. An audit needs both.</param>
public sealed record Payment(string OrderId, decimal Amount, string? RefundedBy = null, string? RefundedThrough = null);

/// <summary>In memory, because this lab is not about data.</summary>
public sealed class PaymentBook
{
    private readonly ConcurrentDictionary<string, Payment> _payments = new(
        Enumerable.Range(1, 9).Select(n => new Payment($"SF-100{n}", n * 100_000m)).ToDictionary(p => p.OrderId));

    public IEnumerable<Payment> All => _payments.Values.OrderBy(p => p.OrderId, StringComparer.Ordinal);

    /// <summary>Asking twice changes nothing: the first refund counts.</summary>
    public Payment? Refund(string orderId, string user, string service) => !_payments.ContainsKey(orderId) ? null
        : _payments.AddOrUpdate(orderId, _ => throw new InvalidOperationException(), (_, p) => p.RefundedBy is null ? p with { RefundedBy = user, RefundedThrough = service } : p);
}
