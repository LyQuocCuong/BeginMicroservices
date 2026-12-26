using System.Diagnostics.Metrics;

namespace ShopFlow.Catalog.Caching;

/// <summary>What to look at when pages are slow or old. Visible in the Aspire dashboard.</summary>
public sealed class CacheMetrics
{
    public const string MeterName = "ShopFlow.Catalog";

    private readonly Counter<long> _lookups, _rejected, _redisFailures, _refreshFailures;

    public CacheMetrics(IMeterFactory factory)
    {
        var meter = factory.Create(MeterName);
        _lookups = meter.CreateCounter<long>("shopflow.cache.lookups", "{lookup}", "Page lookups, by result: hit, stale or miss");
        _rejected = meter.CreateCounter<long>("shopflow.database.rejected", "{query}", "Page queries turned away by the database gate");
        _redisFailures = meter.CreateCounter<long>("shopflow.redis.failures", "{call}", "Redis calls that failed, timed out or were not even tried");
        _refreshFailures = meter.CreateCounter<long>("shopflow.cache.refresh_failures", "{page}", "Background refreshes that failed: the old page stays");
    }

    public void Lookup(string result) => _lookups.Add(1, new KeyValuePair<string, object?>("result", result));
    public void QueryRejected() => _rejected.Add(1);
    public void RedisFailed() => _redisFailures.Add(1);
    public void RefreshFailed() => _refreshFailures.Add(1);
}
