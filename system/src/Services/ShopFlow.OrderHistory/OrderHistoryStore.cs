using System.Diagnostics;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Driver;

namespace ShopFlow.OrderHistory;

/// <summary>One document per order, ready to be shown: no join, no call to another service.</summary>
public sealed record OrderView
{
    [BsonId, BsonGuidRepresentation(GuidRepresentation.Standard)] public required Guid OrderId { get; init; }
    /// <summary>The version of the ORDER, counted by Ordering. The highest one wins.</summary>
    public required int Version { get; init; }
    public required string CustomerId { get; init; }
    public required string Status { get; init; }
    public required DateTime PlacedAt { get; init; }
    public required DateTime ChangedAt { get; init; }
    public required string Currency { get; init; }
    public required decimal Total { get; init; }
    public required IReadOnlyList<OrderLine> Lines { get; init; }

    public static OrderView From(OrderChanged e) => new()
    {
        OrderId = e.OrderId, Version = e.Version, CustomerId = e.CustomerId, Status = e.Status, Currency = e.Currency, Total = e.Total, Lines = e.Lines,
        PlacedAt = e.PlacedAt.UtcDateTime, ChangedAt = e.ChangedAt.UtcDateTime,
    };
}

/// <summary>A message nobody could read. The message itself is still in the log, at this position.</summary>
public sealed record Unreadable([property: BsonId] string Position, string Problem, DateTime FoundAt);

/// <summary>One generation of the read model in MongoDB.</summary>
public sealed class OrderHistoryStore(IMongoDatabase database, string generation)
{
    private readonly IMongoCollection<OrderView> _orders = database.GetCollection<OrderView>($"orders_{generation}");
    private readonly IMongoCollection<Unreadable> _unreadable = database.GetCollection<Unreadable>($"unreadable_{generation}");

    /// <summary>For the history page: one customer, newest first.</summary>
    public Task CreateIndexAsync(CancellationToken ct) => _orders.Indexes.CreateOneAsync(
        new CreateIndexModel<OrderView>(Builders<OrderView>.IndexKeys.Ascending(o => o.CustomerId).Descending(o => o.PlacedAt)), cancellationToken: ct);

    /// <summary>
    /// Every event carries the whole order, so saving means: replace the document if this version is higher. The same batch twice, or
    /// events in the wrong order, end in the same documents.
    /// </summary>
    public async Task SaveAsync(IEnumerable<OrderChanged> batch, CancellationToken ct = default)
    {
        var newest = batch.GroupBy(e => e.OrderId).Select(order => OrderView.From(order.MaxBy(e => e.Version)!)).ToList();
        // The filter finds nothing when the stored version is the same or higher; the upsert then tries to insert, and the id is taken.
        // Taken by an OLDER version is possible once, when two consumers insert at the same moment: hence the second round.
        for (var round = 1; newest.Count > 0 && round <= 2; round++)
        {
            try
            {
                await _orders.BulkWriteAsync(newest.Select(view => new ReplaceOneModel<OrderView>(
                    Builders<OrderView>.Filter.Where(o => o.OrderId == view.OrderId && o.Version < view.Version), view) { IsUpsert = true }),
                    new BulkWriteOptions { IsOrdered = false }, ct);
                return;
            }
            catch (MongoBulkWriteException<OrderView> e) when (e.WriteConcernError is null && e.WriteErrors.All(w => w.Category == ServerErrorCategory.DuplicateKey))
            {
                newest = [.. e.WriteErrors.Select(w => newest[w.Index])];
            }
        }
    }

    /// <summary>Put aside, so that one bad message does not hold up all the orders behind it. Safe to repeat.</summary>
    public Task ParkAsync(string position, string problem, CancellationToken ct = default) =>
        _unreadable.ReplaceOneAsync(u => u.Position == position, new Unreadable(position, problem, DateTime.UtcNow), new ReplaceOptions { IsUpsert = true }, ct);

    public async Task<IReadOnlyList<OrderView>> ListAsync(string customerId, int take, CancellationToken ct = default) =>
        await _orders.Find(o => o.CustomerId == customerId).SortByDescending(o => o.PlacedAt).Limit(take).ToListAsync(ct);

    /// <summary>Read your own writes: true as soon as this order is here in at least this version, false when it takes too long.</summary>
    public async Task<bool> WaitForAsync(Guid orderId, int version, TimeSpan maxWait, CancellationToken ct = default)
    {
        var started = Stopwatch.GetTimestamp();
        while (!await _orders.Find(o => o.OrderId == orderId && o.Version >= version).AnyAsync(ct))
        {
            if (Stopwatch.GetElapsedTime(started) >= maxWait) return false;
            await Task.Delay(TimeSpan.FromMilliseconds(20), ct);
        }
        return true;
    }

    public Task<long> CountAsync(CancellationToken ct = default) => _orders.CountDocumentsAsync(FilterDefinition<OrderView>.Empty, cancellationToken: ct);
    public Task<long> CountUnreadableAsync(CancellationToken ct = default) => _unreadable.CountDocumentsAsync(FilterDefinition<Unreadable>.Empty, cancellationToken: ct);
}
