namespace ShopFlow.Catalog;

public sealed class DatabaseBusyException() : Exception("Too many page queries are running already.");

/// <summary>
/// Level 5: this replica sends at most N page queries to PostgreSQL at the same time. A short queue absorbs a burst, everybody after
/// that is turned away at once. Checkout does not pass here: its connections stay free when the pages are in trouble.
/// </summary>
public sealed class DatabaseGate(CatalogSettings settings, CatalogMetrics metrics) : IDisposable
{
    public async Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> query, CancellationToken ct)
    {
        if (!settings.DatabaseGate) return await query(ct);

        // TODO Lab 13 (6): a ConcurrencyLimiter (System.Threading.RateLimiting) with settings.MaxPageQueries places and a queue of
        //   settings.MaxWaitingPageQueries, oldest first. No place and no room in the queue: metrics.QueryRejected() and
        //   DatabaseBusyException, at once. The place must come back when the query fails, too. Create ONE limiter, not one per call.
        throw new NotImplementedException("TODO Lab 13 (6)");
    }

    public void Dispose() { }
}
