namespace ShopFlow.Shop;

public interface IPayments
{
    /// <summary>Asks the bank. True: the customer has paid. The order id makes a second call harmless.</summary>
    Task<bool> ChargeAsync(Guid orderId, decimal amount, CancellationToken ct);
}

/// <summary>A bank takes its time, and it does not get slower when we are busy. It waits, it uses no CPU.</summary>
public sealed class FakePayments(TimeSpan takes) : IPayments
{
    public async Task<bool> ChargeAsync(Guid orderId, decimal amount, CancellationToken ct)
    {
        await Task.Delay(takes, ct);
        return true;
    }
}
