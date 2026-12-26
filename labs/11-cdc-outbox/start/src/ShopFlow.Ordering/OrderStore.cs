using Npgsql;

namespace ShopFlow.Ordering;

public sealed class OrderStore(NpgsqlDataSource db)
{
    /// <summary>Break 2 renames this column. It is private to Ordering, so nobody outside should notice.</summary>
    public string AmountColumn { get; init; } = "total_amount";

    /// <summary>Called right before COMMIT is sent. The drill measures from here.</summary>
    public Action<OrderEvent>? BeforeCommit { get; init; }

    public Task<OrderEvent> PlaceAsync(string orderId, string customer, string country, decimal amount, CancellationToken ct = default) =>
        ChangeAsync(OrderEventType.OrderPlaced,
            $"INSERT INTO ordering.orders (id, customer, country, {AmountColumn}, status, version, placed_at) VALUES ($1, $2, $3, $4, 'Placed', 1, now()) RETURNING id, version, country, {AmountColumn}",
            [orderId, customer, country, amount], ct);

    public Task<OrderEvent> PayAsync(string orderId, CancellationToken ct = default) =>
        ChangeAsync(OrderEventType.OrderPaid,
            $"UPDATE ordering.orders SET status = 'Paid', version = version + 1 WHERE id = $1 AND status = 'Placed' RETURNING id, version, country, {AmountColumn}",
            [orderId], ct);

    private async Task<OrderEvent> ChangeAsync(OrderEventType type, string sql, object[] values, CancellationToken ct)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);

        OrderEvent e;
        await using (var command = new NpgsqlCommand(sql, connection, tx))
        {
            foreach (var value in values) command.Parameters.AddWithValue(value);
            await using var row = await command.ExecuteReaderAsync(ct);
            if (!await row.ReadAsync(ct)) throw new InvalidOperationException($"No order to change for {type}");
            e = new OrderEvent(Guid.CreateVersion7(), row.GetString(0), row.GetInt32(1), type, row.GetString(2), row.GetDecimal(3), DateTimeOffset.UtcNow);
        }
        await AddToOutboxAsync(tx, e, ct);

        BeforeCommit?.Invoke(e);
        await tx.CommitAsync(ct);
        return e;
    }

    /// <summary>The event is written by the transaction that changes the order: both are saved, or neither.</summary>
    private static Task AddToOutboxAsync(NpgsqlTransaction tx, OrderEvent e, CancellationToken ct)
    {
        // TODO Lab 11 (1): insert one row into ordering.outbox, through the connection AND the transaction of `tx`.
        // The columns are in OrderingDatabase.cs. aggregatetype becomes the topic (orders -> orders.v1), aggregateid the Kafka key.
        // payload is e.ToJson() as jsonb. occurred_at has no time zone: store UTC ("$5 AT TIME ZONE 'utc'" with a DateTimeOffset).
        throw new NotImplementedException("TODO Lab 11 (1)");
    }
}
