namespace ShopFlow.Catalog.Caching;

public static class Expiry
{
    /// <summary>Between 80% and 120% of <paramref name="ttl"/>: pages stored in the same second do not expire in the same second.</summary>
    public static TimeSpan WithJitter(TimeSpan ttl) => ttl * (0.8 + Random.Shared.NextDouble() * 0.4);
}
