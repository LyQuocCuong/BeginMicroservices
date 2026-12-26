using System.Net;
using Microsoft.Extensions.Http.Resilience;
using Polly;

namespace ShopFlow.Ordering;

public sealed record ProductInfo(string Sku, decimal Price);

public sealed class CatalogClient(HttpClient http)
{
    /// <returns>null when Catalog does not know this product.</returns>
    public async Task<ProductInfo?> FindAsync(string sku, CancellationToken ct)
    {
        using var response = await http.GetAsync($"/products/{Uri.EscapeDataString(sku)}", ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        return await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<ProductInfo>(ct);
    }

    /// <summary>Three attempts of at most half a second. A customer waits, so two seconds are the end in any case (Lab 07).</summary>
    public static void Patience(ResiliencePipelineBuilder<HttpResponseMessage> pipeline)
    {
        // TODO Lab 19 (5): 2 seconds in all, 2 retries with a short pause, 500 ms for one attempt (Lab 07). Two traps wait here:
        //   a test that never ends (whose clock does Polly use?) and "half an answer" (does the retry see the body of an answer?).
    }
}
