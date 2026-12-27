using System.Collections.Concurrent;

namespace ShopFlow.Shop.Releases;

/// <summary>Release "dune": the page shows the last price changes of the product.</summary>
public sealed class PriceChart(PriceHistory history) : IPageExtra
{
    public Task<string> RenderAsync(Product product, CancellationToken ct) =>
        Task.FromResult($"<ol>{string.Concat(history.Last(product.Id, 20).Select(c => $"<li>{c.At:HH:mm:ss} {c.Price}</li>"))}</ol>");
}

/// <summary>Only what the page shows: the last 20 changes of each product. The memory has a limit that we can calculate.</summary>
public sealed class PriceHistory
{
    public const int Kept = 20;
    private readonly ConcurrentDictionary<int, Queue<PriceChange>> _changes = new();

    public void Add(PriceChange change)
    {
        var last = _changes.GetOrAdd(change.ProductId, _ => new(Kept + 1));
        lock (last)
        {
            last.Enqueue(change);
            if (last.Count > Kept) last.Dequeue();
        }
    }

    /// <summary>The newest first.</summary>
    public IReadOnlyList<PriceChange> Last(int productId, int count)
    {
        if (!_changes.TryGetValue(productId, out var last)) return [];
        lock (last) return [.. last.Reverse().Take(count)];
    }
}

public sealed class PriceHistoryRecorder(PriceFeed feed, PriceHistory history) : IHostedService
{
    public Task StartAsync(CancellationToken ct) { feed.Changed += history.Add; return Task.CompletedTask; }
    public Task StopAsync(CancellationToken ct) { feed.Changed -= history.Add; return Task.CompletedTask; }
}
