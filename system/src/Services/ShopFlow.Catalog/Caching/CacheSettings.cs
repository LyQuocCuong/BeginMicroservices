namespace ShopFlow.Catalog.Caching;

/// <summary>Section "Cache". The numbers are those of Lab 13.</summary>
public sealed class CacheSettings
{
    /// <summary>How long a page counts as fresh, plus or minus 20%.</summary>
    public TimeSpan Ttl { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>How long an old page is kept for the day PostgreSQL or Redis cannot answer.</summary>
    public TimeSpan KeepStale { get; set; } = TimeSpan.FromMinutes(10);

    public TimeSpan RedisTimeout { get; set; } = TimeSpan.FromMilliseconds(200);
    public TimeSpan RedisBreak { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Page queries of ONE replica running at the same time, and how many more may wait for their turn.</summary>
    public int MaxPageQueries { get; set; } = 4;
    public int MaxWaitingPageQueries { get; set; } = 40;

    /// <summary>Also a limit for somebody who asks for a million products that do not exist: "not found" is cached too.</summary>
    public int MemoryLimitMb { get; set; } = 64;
}
