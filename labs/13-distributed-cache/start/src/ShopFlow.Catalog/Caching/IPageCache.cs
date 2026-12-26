namespace ShopFlow.Catalog.Caching;

public interface IPageCache
{
    /// <summary>The cached page, or the result of <paramref name="load"/>. "This page does not exist" (null) is cached as well.</summary>
    /// <param name="tag">The group this page is invalidated with.</param>
    ValueTask<T?> GetAsync<T>(string key, string tag, Func<CancellationToken, Task<T?>> load, CancellationToken ct) where T : class;

    /// <summary>Everything cached with this tag is out of date.</summary>
    ValueTask InvalidateAsync(string tag, CancellationToken ct);
}

/// <summary>Level 0.</summary>
public sealed class NoCache(CatalogMetrics metrics) : IPageCache
{
    public async ValueTask<T?> GetAsync<T>(string key, string tag, Func<CancellationToken, Task<T?>> load, CancellationToken ct) where T : class
    {
        metrics.Lookup("miss");
        return await load(ct);
    }

    public ValueTask InvalidateAsync(string tag, CancellationToken ct) => default;
}
