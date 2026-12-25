using System.Diagnostics;
using MongoDB.Driver;

namespace ShopFlow.ReadModels;

public enum HistorySort { NewestPlaced, NewestShipped }
public sealed record HistoryFilter(
    string? CustomerId = null, OrderStatus? Status = null, string? PaymentMethod = null, string? Carrier = null, HistorySort Sort = HistorySort.NewestPlaced);
public sealed record HistoryPage(long Total, IReadOnlyList<OrderView> Orders);

/// <summary>How a batch of events changes a document. <see cref="OrderProjection.Apply"/>, or the broken one of Break 1.</summary>
public delegate OrderView Projection(OrderView? view, OrderEvent e, PersonalData person);

/// <summary>One generation of the MongoDB read model: one collection, one document per order.</summary>
public sealed class OrderHistoryStore(IMongoDatabase database, PersonalDataVault vault, string generation, Projection? projection = null)
{
    public const string CollectionPrefix = "orders_";
    private readonly Projection _apply = projection ?? OrderProjection.Apply;

    public string Generation => generation;
    public IMongoCollection<OrderView> Orders { get; } = database.GetCollection<OrderView>(CollectionPrefix + generation);

    public Task CreateIndexesAsync(CancellationToken ct = default)
    {
        var keys = Builders<OrderView>.IndexKeys;
        return Orders.Indexes.CreateManyAsync(
        [
            new(keys.Ascending(o => o.CustomerId).Descending(o => o.PlacedAt)),                                 // the history page
            new(keys.Ascending(o => o.Carrier).Ascending(o => o.PaymentMethod).Descending(o => o.ShippedAt)),   // the support grid: equality, then sort
        ], ct);
    }

    /// <summary>
    /// Folds a batch of events into the documents. Safe to repeat. Returns EVERY document of the batch, also the unchanged ones:
    /// after a crash between MongoDB and Elasticsearch the events come again, and the index still needs them.
    /// </summary>
    public async Task<IReadOnlyCollection<OrderView>> SaveAsync(IReadOnlyCollection<OrderEvent> batch, CancellationToken ct = default)
    {
        var byOrder = batch.GroupBy(e => e.OrderId).ToDictionary(g => g.Key, g => g.ToList());
        for (var attempt = 1; ; attempt++)
        {
            // Keys are read again for every attempt, never cached: a key may be destroyed at any moment.
            var sealedEvents = batch.Where(e => e.Person is not null).ToList();
            var keys = await vault.KeysAsync([.. sealedEvents.Select(e => e.CustomerId).Distinct()], ct);
            var people = sealedEvents.DistinctBy(e => e.OrderId)
                .ToDictionary(e => e.OrderId, e => PersonalDataVault.Open(keys.GetValueOrDefault(e.CustomerId), e.CustomerId, e.Person));

            var before = (await Orders.Find(Builders<OrderView>.Filter.In(o => o.OrderId, byOrder.Keys)).ToListAsync(ct)).ToDictionary(o => o.OrderId);
            List<OrderView> after = [];
            List<WriteModel<OrderView>> writes = [];
            foreach (var (id, events) in byOrder)
            {
                var old = before.GetValueOrDefault(id);
                var view = events.Aggregate(old, (v, e) => _apply(v, e, people.GetValueOrDefault(id, PersonalData.Erased)))!;
                if (!ReferenceEquals(old, view))
                {
                    view = view with { Revision = (old?.Revision ?? 0) + 1 };
                    writes.Add(old is null ? new InsertOneModel<OrderView>(view)
                        : new ReplaceOneModel<OrderView>(Builders<OrderView>.Filter.Where(o => o.OrderId == id && o.Revision == old.Revision), view));
                }
                after.Add(view);
            }
            if (writes.Count == 0) return after;
            try
            {
                var result = await Orders.BulkWriteAsync(writes, new BulkWriteOptions { IsOrdered = false }, ct);
                if (result.InsertedCount + result.MatchedCount == writes.Count) return after;
            }
            catch (MongoBulkWriteException e) when (e.WriteErrors.All(w => w.Category == ServerErrorCategory.DuplicateKey)) { }

            // Somebody else changed one of the documents (an erasure, a consumer that lost its partition): read again, fold again.
            if (attempt == 10) throw new InvalidOperationException($"Batch of {batch.Count} events still conflicts after {attempt} attempts");
        }
    }

    public async Task<HistoryPage> ListAsync(HistoryFilter filter, int take = 20, CancellationToken ct = default)
    {
        var f = Builders<OrderView>.Filter;
        var where = f.Empty;
        if (filter.CustomerId is { } customer) where &= f.Eq(o => o.CustomerId, customer);
        if (filter.Status is { } status) where &= f.Eq(o => o.Status, status);
        if (filter.PaymentMethod is { } method) where &= f.Eq(o => o.PaymentMethod, method);
        if (filter.Carrier is { } carrier) where &= f.Eq(o => o.Carrier, carrier);

        var sort = Builders<OrderView>.Sort;
        var total = Orders.CountDocumentsAsync(where, cancellationToken: ct);
        var page = Orders.Find(where).Sort(filter.Sort == HistorySort.NewestPlaced ? sort.Descending(o => o.PlacedAt) : sort.Descending(o => o.ShippedAt))
            .Limit(take).ToListAsync(ct);
        return new HistoryPage(await total, await page);
    }

    public Task<OrderView?> GetAsync(string orderId, CancellationToken ct = default) => Orders.Find(o => o.OrderId == orderId).FirstOrDefaultAsync(ct)!;

    /// <summary>Read your own writes: waits until this order is at least at <paramref name="version"/>. False = not in time, show it anyway and say so.</summary>
    public async Task<bool> WaitForAsync(string orderId, int version, TimeSpan timeout, CancellationToken ct = default)
    {
        var clock = Stopwatch.StartNew();
        while (true)
        {
            if (await Orders.Find(o => o.OrderId == orderId && o.Version >= version).AnyAsync(ct)) return true;
            if (clock.Elapsed >= timeout) return false;
            await Task.Delay(TimeSpan.FromMilliseconds(20), ct);
        }
    }

    /// <summary>Orders with a missing event. When the lag is 0 this list must be empty: put an alert on it.</summary>
    public Task<List<OrderView>> GapsAsync(int take = 100, CancellationToken ct = default) =>
        Orders.Find(Builders<OrderView>.Filter.SizeGt(o => o.Pending, 0)).Limit(take).ToListAsync(ct);
}
