using System.Collections.Concurrent;
using System.Threading.Channels;

namespace ShopFlow.Inventory;

/// <summary>Stock levels in memory, and the people who watch them.</summary>
public sealed class StockBook
{
    private readonly ConcurrentDictionary<string, int> _onHand = new();
    private readonly ConcurrentDictionary<StockWatch, byte> _watches = new();

    public StockBook()
    {
        for (var i = 1; i <= 1000; i++) _onHand[$"SKU-{i:D6}"] = 10 + i % 90;
    }

    public int Watchers => _watches.Count;

    public int OnHand(string sku) => _onHand.GetValueOrDefault(sku);

    public void Set(string sku, int onHand)
    {
        _onHand[sku] = onHand;
        foreach (var watch in _watches.Keys) watch.Notify(sku);
    }

    /// <summary>Starts watching. Every requested SKU counts as "changed" once, so the watcher begins with a full picture.</summary>
    public StockWatch Watch(IEnumerable<string> skus)
    {
        var watch = new StockWatch(skus, w => _watches.TryRemove(w, out _));
        _watches[watch] = 0;
        watch.NotifyAll();
        return watch;
    }
}

/// <summary>
/// The changes one watcher has not seen yet. It remembers WHICH SKUs changed, not every value: a slow reader gets the latest
/// level and skips the ones in between, so its backlog can never be longer than its list of SKUs.
/// </summary>
public sealed class StockWatch(IEnumerable<string> skus, Action<StockWatch> onDispose) : IDisposable
{
    private readonly HashSet<string> _skus = [.. skus];
    private readonly HashSet<string> _pending = [];
    private readonly Channel<string> _queue = Channel.CreateUnbounded<string>();

    internal void NotifyAll() { foreach (var sku in _skus) Notify(sku); }

    internal void Notify(string sku)
    {
        if (!_skus.Contains(sku)) return;
        lock (_pending) if (!_pending.Add(sku)) return;   // already waiting to be sent
        _queue.Writer.TryWrite(sku);
    }

    /// <summary>Waits for the next SKU whose level must be sent. Read the level AFTER this returns.</summary>
    public async ValueTask<string> NextAsync(CancellationToken ct)
    {
        var sku = await _queue.Reader.ReadAsync(ct);
        lock (_pending) _pending.Remove(sku);
        return sku;
    }

    public void Dispose() => onDispose(this);
}

/// <summary>Fault injection: while it is on, GetStock never answers.</summary>
public sealed class StockFault
{
    private volatile TaskCompletionSource? _hang;

    public void Hang() => _hang = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public void Recover() { _hang?.TrySetResult(); _hang = null; }

    public Task WaitAsync(CancellationToken ct) => _hang?.Task.WaitAsync(ct) ?? Task.CompletedTask;
}
