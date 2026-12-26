namespace ShopFlow.Catalog.Caching;

public static class Expiry
{
    /// <summary>Between 80% and 120% of <paramref name="ttl"/>: pages stored in the same second do not expire in the same second.</summary>
    public static TimeSpan WithJitter(TimeSpan ttl) =>
        // TODO Lab 13 (1): a random time in that range, a new one for every call. Every value in the range is equally likely.
        throw new NotImplementedException("TODO Lab 13 (1)");
}
