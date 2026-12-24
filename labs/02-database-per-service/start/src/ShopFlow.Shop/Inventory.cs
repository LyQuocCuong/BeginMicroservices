using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ShopFlow.Shop.Migration;

namespace ShopFlow.Shop;

/// <summary>
/// What the rest of ShopFlow sees of Inventory. The callers never learn that the tables are moving: this class is the
/// seam (branch by abstraction) that has to exist BEFORE the first row is copied.
/// </summary>
public sealed class Inventory(PhaseGate gate, StockStore old, StockStore @new, ILogger<Inventory>? logger = null)
{
    private readonly ILogger _logger = logger ?? NullLogger<Inventory>.Instance;
    private long _failedCopies;

    public long FailedCopies => Interlocked.Read(ref _failedCopies);

    public static Inventory Create(Databases databases, ILogger<Inventory>? logger = null) =>
        new(new PhaseGate(databases.Gate), new StockStore(databases.Old), new StockStore(databases.New), logger);

    public async Task<ReserveOutcome> ReserveAsync(Guid orderId, string sku, int quantity, CancellationToken ct)
    {
        await using var pass = await gate.EnterAsync(ct);
        var (primary, secondary) = Route(pass.Phase);

        // TODO Lab 02 (2): the dual write. Copy the change to the secondary with CopyAsync, while the pass is still held.
        // ReleaseAsync below does the same for an undo. What happens to the customer's order if the copy fails?
        var (outcome, change) = await primary.ReserveAsync(orderId, sku, quantity, ct);
        return outcome;
    }

    public async Task ReleaseAsync(Guid orderId, string sku, CancellationToken ct)
    {
        await using var pass = await gate.EnterAsync(ct);
        var (primary, secondary) = Route(pass.Phase);

        var change = await primary.ReleaseAsync(orderId, sku, ct);
        if (change is not null && secondary is not null) await CopyAsync(secondary, change);
    }

    public async Task<IReadOnlyList<StockRow>> GetManyAsync(string[] skus, CancellationToken ct) =>
        await (await gate.PeekAsync(ct) >= Phase.ReadNew ? @new : old).GetManyAsync(skus, ct);

    public async Task<StockRow?> GetAsync(string sku, CancellationToken ct) => (await GetManyAsync([sku], ct)).SingleOrDefault();

    private (StockStore Primary, StockStore? Secondary) Route(Phase phase) => phase switch
    {
        Phase.OldOnly => (old, null),
        Phase.DualWrite or Phase.ReadNew => (old, @new),
        Phase.NewPrimary => (@new, old),
        _ => (@new, null),
    };

    /// <summary>
    /// The second write of a dual write. The customer's order is already safe in the primary, so a failure here must not
    /// fail the order: count it, log it, and let verify + repair close the gap. That is also why a dual write alone is
    /// never proof that two databases agree.
    /// </summary>
    private async Task CopyAsync(StockStore secondary, StockChange change)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            await secondary.ApplyAsync(change, timeout.Token);
        }
        catch (Exception ex)
        {
            Interlocked.Increment(ref _failedCopies);
            _logger.LogWarning(ex, "Copy of {Sku} v{Version} failed; repair will pick it up", change.Stock.Sku, change.Stock.Version);
        }
    }
}
