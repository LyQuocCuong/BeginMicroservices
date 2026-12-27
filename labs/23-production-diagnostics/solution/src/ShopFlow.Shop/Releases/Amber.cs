namespace ShopFlow.Shop.Releases;

/// <summary>Release "amber": the page shows the price of this very moment, also when it changes while the page is being made.</summary>
public sealed class LivePrice : IPageExtra, IDisposable
{
    private readonly PriceFeed _feed;
    private readonly char[] _page = new char[10_000];
    private Product? _product;
    private decimal? _latest;

    public LivePrice(PriceFeed feed)
    {
        _feed = feed;
        _feed.Changed += OnChanged;
    }

    // The feed lives as long as the service. While we are on its list, it keeps this object alive, and calls it for every price.
    // The container calls Dispose at the end of the request.
    public void Dispose() => _feed.Changed -= OnChanged;

    private void OnChanged(PriceChange change)
    {
        if (change.ProductId == _product?.Id) _latest = change.Price;
    }

    public Task<string> RenderAsync(Product product, CancellationToken ct)
    {
        _product = product;
        var text = $"<p>Now: {_latest ?? product.Price}</p>";
        text.CopyTo(_page);
        return Task.FromResult(new string(_page, 0, text.Length));
    }
}
