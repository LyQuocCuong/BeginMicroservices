using System.Diagnostics;
using System.Threading.RateLimiting;

namespace ShopFlow.Gateway;

/// <summary>
/// Plugs the shared counter into the ASP.NET Core middleware, so routes, policies, 429 handling and metrics stay the same.
/// While Redis is away it falls back to a local window of limit / replicas: roughly right beats "no limit" and "shop closed".
/// </summary>
public sealed class RedisFixedWindowLimiter(RedisCounter counter, string clientId, int permitLimit, RateLimitSettings settings) : RateLimiter
{
    private readonly Lazy<FixedWindowRateLimiter> _local = new(() =>
        new(ClientRateLimiting.LocalWindow(Math.Max(1, permitLimit / settings.Replicas), settings)));
    private long _lastUsed = Stopwatch.GetTimestamp();

    // The middleware drops limiters that have been idle for a while. Without this, one object per IP address stays forever.
    public override TimeSpan? IdleDuration => Stopwatch.GetElapsedTime(Volatile.Read(ref _lastUsed));

    public override RateLimiterStatistics? GetStatistics() => null;

    // The middleware first asks synchronously. Asking Redis would block a thread, so answer "not yet": it then calls AcquireAsync.
    protected override RateLimitLease AttemptAcquireCore(int permitCount) => Lease.Refused(null);

    protected override async ValueTask<RateLimitLease> AcquireAsyncCore(int permitCount, CancellationToken cancellationToken)
    {
        Volatile.Write(ref _lastUsed, Stopwatch.GetTimestamp());
        // TODO Lab 06 (6): ask the shared counter (TryCountAsync). Up to permitLimit: Lease.Granted. Above: Lease.Refused with the
        // time until the window ends.
        // TODO Lab 06 (7): no count means Redis is away. Decide what is right for a shop, and use _local for it.
        await Task.CompletedTask;
        throw new NotImplementedException("TODO Lab 06 (6)");
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && _local.IsValueCreated) _local.Value.Dispose();
    }

    private sealed class Lease(bool acquired, TimeSpan? retryAfter) : RateLimitLease
    {
        public static readonly Lease Granted = new(true, null);
        public static Lease Refused(TimeSpan? retryAfter) => new(false, retryAfter);

        public override bool IsAcquired => acquired;
        public override IEnumerable<string> MetadataNames => retryAfter is null ? [] : [MetadataName.RetryAfter.Name];

        public override bool TryGetMetadata(string metadataName, out object? metadata)
        {
            metadata = metadataName == MetadataName.RetryAfter.Name ? retryAfter : null;
            return metadata is not null;
        }
    }
}
