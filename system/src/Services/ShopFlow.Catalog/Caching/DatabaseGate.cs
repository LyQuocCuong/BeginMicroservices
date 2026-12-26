using System.Threading.RateLimiting;

namespace ShopFlow.Catalog.Caching;

public sealed class DatabaseBusyException() : Exception("Too many page queries are running already.");

/// <summary>
/// This replica sends at most N page queries to PostgreSQL at the same time. A short queue absorbs a burst, everybody after that is
/// turned away at once. Prices for orders do not pass here: when the pages are in trouble, the shop still sells.
/// </summary>
public sealed class DatabaseGate(CacheSettings settings, CacheMetrics metrics) : IDisposable
{
    private readonly ConcurrencyLimiter _limiter = new(new ConcurrencyLimiterOptions
    {
        PermitLimit = settings.MaxPageQueries,
        QueueLimit = settings.MaxWaitingPageQueries,
        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
    });

    public async Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> query, CancellationToken ct)
    {
        using var permit = await _limiter.AcquireAsync(1, ct);
        if (permit.IsAcquired) return await query(ct);
        metrics.QueryRejected();
        throw new DatabaseBusyException();
    }

    public void Dispose() => _limiter.Dispose();
}
