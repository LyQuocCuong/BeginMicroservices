using System.Net;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Http.Resilience;
using Polly;

namespace ShopFlow.Ordering;

/// <summary>Required: without it, an answer that has no price would be read as a price of 0.</summary>
public sealed record ProductInfo(string Sku, [property: JsonRequired] decimal UnitPrice);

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
        // Polly takes the clock of the container by itself. With the fake clock of a test, a pause of 50 ms would never end.
        pipeline.TimeProvider = TimeProvider.System;
        pipeline.AddTimeout(TimeSpan.FromSeconds(2))
            .AddRetry(new HttpRetryStrategyOptions { MaxRetryAttempts = 2, Delay = TimeSpan.FromMilliseconds(50), UseJitter = true, BackoffType = DelayBackoffType.Exponential })
            .AddTimeout(TimeSpan.FromMilliseconds(500));
    }
}

/// <summary>
/// Retries and timeouts of an HttpClient normally end at the headers: the body is read later, outside of them. This handler sits
/// inside and reads the whole answer, so a line that breaks in the middle of the body is one more reason to ask again.
/// </summary>
public sealed class WholeAnswer : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var response = await base.SendAsync(request, ct);
        try { await response.Content.LoadIntoBufferAsync(ct); return response; }
        catch { response.Dispose(); throw; }
    }
}
