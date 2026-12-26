using System.Collections.Concurrent;
using System.Diagnostics.Metrics;

namespace ShopFlow.Catalog;

/// <summary>
/// Meter "ShopFlow.Catalog". Any collector can read it (dotnet-counters here, OpenTelemetry in Lab 20); /stats shows the same totals.
/// </summary>
public sealed class CatalogMetrics
{
    public const string MeterName = "ShopFlow.Catalog";

    private readonly Counter<long> _lookups, _queries, _rejected, _redisFailures, _invalidations, _refreshFailures;
    private readonly ConcurrentDictionary<string, long> _totals = new();

    public CatalogMetrics(IMeterFactory factory)
    {
        var meter = factory.Create(MeterName);
        _lookups = meter.CreateCounter<long>("shopflow.cache.lookups", "{lookup}", "Page lookups, by result: hit, stale or miss");
        _queries = meter.CreateCounter<long>("shopflow.database.page_queries", "{query}", "Page queries sent to PostgreSQL");
        _rejected = meter.CreateCounter<long>("shopflow.database.rejected", "{query}", "Page queries turned away by the database gate");
        _redisFailures = meter.CreateCounter<long>("shopflow.redis.failures", "{call}", "Redis calls that failed, timed out or were not even tried");
        _invalidations = meter.CreateCounter<long>("shopflow.cache.invalidations", "{tag}", "Tags invalidated on this replica");
        _refreshFailures = meter.CreateCounter<long>("shopflow.cache.refresh_failures", "{page}", "Background refreshes that failed: the old page stays");
    }

    /// <summary>hit: a fresh page from memory or Redis · stale: an old page while a new one is fetched · miss: this request had to wait.</summary>
    public void Lookup(string result) => Add(_lookups, "lookups_" + result, new("result", result));

    public void PageQuery() => Add(_queries, "page_queries");
    public void QueryRejected() => Add(_rejected, "rejected");
    public void RedisFailure() => Add(_redisFailures, "redis_failures");
    public void Invalidated() => Add(_invalidations, "invalidations");
    public void RefreshFailed() => Add(_refreshFailures, "refresh_failures");

    public long Total(string name) => _totals.GetValueOrDefault(name);
    public IReadOnlyDictionary<string, long> Totals => _totals;

    private void Add(Counter<long> counter, string name, KeyValuePair<string, object?>? tag = null)
    {
        if (tag is { } t) counter.Add(1, t); else counter.Add(1);
        _totals.AddOrUpdate(name, 1, (_, n) => n + 1);
    }
}
