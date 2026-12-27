namespace ShopFlow.Shop.Releases;

/// <summary>Release "dune": the page shows the last price changes of the product.</summary>
public sealed class PriceChart(PriceHistory history) : IPageExtra
{
    public Task<string> RenderAsync(Product product, CancellationToken ct) =>
        Task.FromResult($"<ol>{string.Concat(history.Last(product.Id, 20).Select(c => $"<li>{c.At:HH:mm:ss} {c.Price}</li>"))}</ol>");
}

public sealed class PriceHistory
{
    private readonly List<PriceChange> _changes = [];

    public void Add(PriceChange change) { lock (_changes) _changes.Add(change); }

    /// <summary>The newest first.</summary>
    public IReadOnlyList<PriceChange> Last(int productId, int count)
    {
        PriceChange[] all;
        lock (_changes) all = _changes.ToArray();          // a copy, so that nobody has to wait while we search
        return [.. all.Where(c => c.ProductId == productId).OrderByDescending(c => c.At).Take(count)];
    }
}

public sealed class PriceHistoryRecorder(PriceFeed feed, PriceHistory history) : IHostedService
{
    public Task StartAsync(CancellationToken ct) { feed.Changed += history.Add; return Task.CompletedTask; }
    public Task StopAsync(CancellationToken ct) { feed.Changed -= history.Add; return Task.CompletedTask; }
}
