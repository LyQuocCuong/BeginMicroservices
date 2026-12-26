using System.Threading.RateLimiting;

namespace ShopFlow.Catalog;

public sealed class DatabaseBusyException() : Exception("Too many page queries are running already.");

/// <summary>
/// Level 5: this replica sends at most N page queries to PostgreSQL at the same time. A short queue absorbs a burst, everybody after
/// that is turned away at once. Checkout does not pass here: its connections stay free when the pages are in trouble.
/// </summary>
public sealed class DatabaseGate(CatalogSettings settings, CatalogMetrics metrics) : IDisposable
{
    private readonly ConcurrencyLimiter? _limiter = !settings.DatabaseGate ? null : new(new ConcurrencyLimiterOptions
    {
        PermitLimit = settings.MaxPageQueries,
        QueueLimit = settings.MaxWaitingPageQueries,
        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
    });

    public async Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> query, CancellationToken ct)
    {
        if (_limiter is null) return await query(ct);
        using var permit = await _limiter.AcquireAsync(1, ct);
        if (!permit.IsAcquired)
        {
            metrics.QueryRejected();
            throw new DatabaseBusyException();
        }
        return await query(ct);
    }

    public void Dispose() => _limiter?.Dispose();
}
