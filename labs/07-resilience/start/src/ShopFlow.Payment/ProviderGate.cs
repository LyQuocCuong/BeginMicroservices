using System.Threading.RateLimiting;

namespace ShopFlow.Payment;

/// <summary>"I am full." Becomes 503 + Retry-After: come back later, not immediately.</summary>
public sealed class OverloadedException() : Exception("Too many payments are waiting for the bank");

/// <summary>
/// The bank gives us a fixed number of sessions. Work beyond that waits here, in order of arrival.
/// Load shedding: the waiting line is SHORT, and whoever does not fit is told so at once.
/// </summary>
public sealed class ProviderGate(PaymentOptions options) : IDisposable
{
    private readonly ConcurrencyLimiter _sessions = new(new ConcurrencyLimiterOptions
    {
        PermitLimit = options.Sessions,
        // TODO Lab 07 (6): respect options.MaxWaiting (0 = no limit). Today everybody may wait, for ever.
        QueueLimit = int.MaxValue,
        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
    });
    private long _shed;
    private long _expired;

    public long Waiting => _sessions.GetStatistics()?.CurrentQueuedCount ?? 0;

    /// <summary>Requests turned away because the line was full.</summary>
    public long Shed => Interlocked.Read(ref _shed);

    /// <summary>Requests that left the line because nobody was waiting for the answer any more.</summary>
    public long Expired => Interlocked.Read(ref _expired);

    public async Task<IDisposable> EnterAsync(CancellationToken ct)
    {
        RateLimitLease session;
        try
        {
            // TODO Lab 07 (6): the token fires when the caller's budget is spent. With options.DropExpired, leave the line then.
            session = await _sessions.AcquireAsync(1, CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
            Interlocked.Increment(ref _expired);
            throw;
        }
        if (session.IsAcquired) return session;

        session.Dispose();
        Interlocked.Increment(ref _shed);
        throw new OverloadedException();
    }

    public void Dispose() => _sessions.Dispose();
}
