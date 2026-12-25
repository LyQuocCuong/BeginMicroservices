namespace ShopFlow.Resilience;

/// <summary>
/// Limits retries to a share of the traffic. Every first attempt puts <c>ratio</c> of a token in, every retry takes a whole one out.
/// A few random failures are all retried; when everything fails, the extra load stays near <c>ratio</c>.
/// One instance per dependency and process.
/// </summary>
public sealed class RetryBudget(double ratio, int reserve = 10)
{
    private readonly Lock _lock = new();
    private double _tokens = reserve;

    public void OnFirstAttempt()
    {
        lock (_lock) _tokens = Math.Min(reserve, _tokens + ratio);
    }

    public bool TryTakeRetry()
    {
        lock (_lock)
        {
            if (_tokens < 1) return false;
            _tokens -= 1;
            return true;
        }
    }
}
