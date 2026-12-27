namespace ShopFlow.Shop.Releases;

/// <summary>Release "blue": the page shows the stars that customers have given. The reviews live in another service.</summary>
public sealed class Stars(HttpClient reviews) : IPageExtra
{
    // await all the way up. With .Result every page keeps a thread for 200 ms, only to wait.
    public async Task<string> RenderAsync(Product product, CancellationToken ct) =>
        $"<p>{await reviews.GetStringAsync($"/reviews/{product.Id}/average", ct)} stars</p>";
}
