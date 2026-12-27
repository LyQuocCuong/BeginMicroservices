using System.Diagnostics;

namespace ShopFlow.Shop;

/// <summary>
/// For how long did we hold the one row that all checkouts of the whole shop have to share?
/// No dashboard shows this by itself: the row uses no CPU, no memory and no disk.
/// </summary>
public sealed class InvoiceCounterMeter
{
    private long _ticks, _times;

    public double Seconds => TimeSpan.FromTicks(Interlocked.Read(ref _ticks)).TotalSeconds;
    public long Times => Interlocked.Read(ref _times);

    public void Held(long since)
    {
        Interlocked.Add(ref _ticks, Stopwatch.GetElapsedTime(since).Ticks);
        Interlocked.Increment(ref _times);
    }
}
