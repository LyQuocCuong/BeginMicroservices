using System.Collections.Concurrent;

namespace ShopFlow.Shop;

// Deliberately in memory: the load test then measures ONE thing, the cost of crossing a process boundary,
// and not the speed of a database.

public sealed class InMemoryCatalog : ICatalog
{
    private readonly Dictionary<string, decimal> _prices = new()
    {
        ["PHONE"] = 20_000_000m,
        ["CASE"] = 250_000m,
        ["YACHT"] = 900_000_000_000m,   // over the payment limit: always declined
    };

    public Task<decimal?> GetPriceAsync(string sku, CancellationToken ct) =>
        Task.FromResult(_prices.TryGetValue(sku, out var price) ? price : (decimal?)null);
}

public sealed class InMemoryInventory(int initialStock = 1_000_000_000) : IInventory
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, int> _stock = new()
    {
        ["PHONE"] = initialStock,
        ["CASE"] = initialStock,
        ["YACHT"] = initialStock,
    };

    public Task<bool> ReserveAsync(string sku, int quantity, CancellationToken ct)
    {
        lock (_gate)
        {
            if (!_stock.TryGetValue(sku, out var available) || available < quantity) return Task.FromResult(false);
            _stock[sku] = available - quantity;
            return Task.FromResult(true);
        }
    }

    public Task ReleaseAsync(string sku, int quantity, CancellationToken ct)
    {
        lock (_gate) _stock[sku] = _stock.GetValueOrDefault(sku) + quantity;
        return Task.CompletedTask;
    }

    public Task<int> GetAvailableAsync(string sku, CancellationToken ct)
    {
        lock (_gate) return Task.FromResult(_stock.GetValueOrDefault(sku));
    }
}

public sealed class InMemoryPayments : IPayments
{
    public const decimal Limit = 1_000_000_000m;
    private readonly ConcurrentDictionary<Guid, decimal> _charges = new();

    public int ChargeCount => _charges.Count;

    public Task<bool> ChargeAsync(Guid orderId, decimal amount, CancellationToken ct) =>
        Task.FromResult(amount <= Limit && _charges.TryAdd(orderId, amount));
}
