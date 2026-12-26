namespace ShopFlow.Catalog;

/// <summary>Section "Catalog". One <see cref="Level"/> contains every level below it, so each step can be measured on its own.</summary>
public sealed class CatalogSettings
{
    public string Database { get; set; } = "";
    public string Redis { get; set; } = "";

    /// <summary>
    /// 0 no cache · 1 cache-aside in Redis · 2 + TTL jitter · 3 HybridCache (memory + Redis, single flight) ·
    /// 4 + Redis guard (timeout, circuit breaker) · 5 + database gate (concurrency limit) · 6 + stale-while-revalidate
    /// </summary>
    public int Level { get; set; } = 6;

    /// <summary>How long a page may be used without asking the database again.</summary>
    public TimeSpan Ttl { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>How long a replica may use its own copy in memory (levels 3-5).</summary>
    public TimeSpan LocalTtl { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Level 6: how long an old page is kept for the day the database or Redis cannot answer.</summary>
    public TimeSpan KeepStale { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>Tell the other replicas about a price change (Redis pub/sub).</summary>
    public bool Broadcast { get; set; } = true;

    public TimeSpan RedisTimeout { get; set; } = TimeSpan.FromMilliseconds(200);
    public TimeSpan RedisBreak { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Page queries of ONE replica running at the same time, and how many more may wait for their turn.</summary>
    public int MaxPageQueries { get; set; } = 4;
    public int MaxWaitingPageQueries { get; set; } = 40;

    public bool Jitter => Level >= 2;
    public bool Hybrid => Level >= 3;
    public bool RedisGuard => Level >= 4;
    public bool DatabaseGate => Level >= 5;
    public bool ServeStale => Level >= 6;
}
