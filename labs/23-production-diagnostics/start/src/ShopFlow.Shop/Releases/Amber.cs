namespace ShopFlow.Shop.Releases;

/// <summary>Release "amber": the page shows the price of this very moment, also when it changes while the page is being made.</summary>
public sealed class LivePrice : IPageExtra
{
    private readonly char[] _page = new char[10_000];
    private Product? _product;
    private decimal? _latest;

    public LivePrice(PriceFeed feed) => feed.Changed += OnChanged;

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
