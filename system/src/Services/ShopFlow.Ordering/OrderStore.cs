using System.Text.Json;
using Npgsql;

namespace ShopFlow.Ordering;

public sealed record OrderLine(string Sku, int Quantity, decimal UnitPrice);

public sealed record Order(Guid Id, string CustomerId, string Status, decimal Total, IReadOnlyList<OrderLine> Lines, DateTimeOffset PlacedAt)
{
    public const string Pending = "Pending", Confirmed = "Confirmed", Cancelled = "Cancelled";
}

public sealed class OrderStore(NpgsqlDataSource db)
{
    // The key lives in the row of the order: they cannot be saved one without the other, and the UNIQUE constraint picks
    // the winner of two simultaneous requests. The customer is part of it: nobody can ask for somebody else's order by guessing a key.
    public const string Schema = """
        CREATE TABLE IF NOT EXISTS orders (
            id uuid PRIMARY KEY, customer_id text NOT NULL, status text NOT NULL, total numeric(18,0) NOT NULL, lines jsonb NOT NULL,
            placed_at timestamptz NOT NULL, idempotency_key text NOT NULL, request_fingerprint bytea NOT NULL,
            UNIQUE (customer_id, idempotency_key));
        """;

    private const string Columns = "id, customer_id, status, total, lines::text, placed_at, request_fingerprint";

    /// <summary>False when the key is taken. A second request at the same moment waits here until the first has committed.</summary>
    public static async Task<bool> InsertAsync(NpgsqlTransaction tx, Order order, IdempotencyKey key, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("""
            INSERT INTO orders (id, customer_id, status, total, lines, placed_at, idempotency_key, request_fingerprint)
            VALUES ($1, $2, $3, $4, $5::jsonb, $6, $7, $8) ON CONFLICT DO NOTHING
            """, tx.Connection, tx);
        foreach (var value in (object[])[order.Id, order.CustomerId, order.Status, order.Total,
            JsonSerializer.Serialize(order.Lines), order.PlacedAt, key.Value, key.Fingerprint]) command.Parameters.AddWithValue(value);
        return await command.ExecuteNonQueryAsync(ct) == 1;
    }

    /// <summary>Pending → Confirmed or Cancelled, once. False when the event came a second time.</summary>
    public static async Task<bool> SettleAsync(NpgsqlTransaction tx, Guid id, string status, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("UPDATE orders SET status = $2 WHERE id = $1 AND status = 'Pending'", tx.Connection, tx);
        command.Parameters.AddWithValue(id);
        command.Parameters.AddWithValue(status);
        return await command.ExecuteNonQueryAsync(ct) == 1;
    }

    public async Task<Order?> FindAsync(Guid id, CancellationToken ct) =>
        (await ReadAsync($"SELECT {Columns} FROM orders WHERE id = $1", ct, id))?.Order;

    public Task<(Order Order, byte[] Fingerprint)?> FindByKeyAsync(IdempotencyKey key, CancellationToken ct) =>
        ReadAsync($"SELECT {Columns} FROM orders WHERE customer_id = $1 AND idempotency_key = $2", ct, key.CustomerId, key.Value);

    private async Task<(Order Order, byte[] Fingerprint)?> ReadAsync(string sql, CancellationToken ct, params object[] values)
    {
        await using var command = db.CreateCommand(sql);
        foreach (var value in values) command.Parameters.AddWithValue(value);
        await using var row = await command.ExecuteReaderAsync(ct);
        if (!await row.ReadAsync(ct)) return null;
        var lines = JsonSerializer.Deserialize<List<OrderLine>>(row.GetString(4))!;
        return (new Order(row.GetGuid(0), row.GetString(1), row.GetString(2), row.GetDecimal(3), lines, row.GetFieldValue<DateTimeOffset>(5)),
            row.GetFieldValue<byte[]>(6));
    }
}
