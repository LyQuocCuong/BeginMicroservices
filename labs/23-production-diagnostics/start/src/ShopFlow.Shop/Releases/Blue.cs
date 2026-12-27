namespace ShopFlow.Shop.Releases;

/// <summary>Release "blue": the page shows the stars that customers have given. The reviews live in another service.</summary>
public sealed class Stars(HttpClient reviews) : IPageExtra
{
    public Task<string> RenderAsync(Product product, CancellationToken ct) => Task.FromResult($"<p>{Average(product.Id)} stars</p>");

    private string Average(int productId) => reviews.GetStringAsync($"/reviews/{productId}/average").Result;
}
