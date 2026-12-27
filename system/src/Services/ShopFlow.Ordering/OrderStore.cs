using System.Text.Json;
using Npgsql;

namespace ShopFlow.Ordering;

public sealed record OrderLine(string Sku, int Quantity, decimal UnitPrice);

/// <param name="InstallmentMonths">0: paid at once.</param>
/// <param name="Version">1 for a new order, plus 1 for every change. Only Ordering counts it; readers use it to tell old news from new.</param>
public sealed record Order(Guid Id, int Version, string CustomerId, string Status, decimal Total, IReadOnlyList<OrderLine> Lines, DateTimeOffset PlacedAt,
    int InstallmentMonths = 0)
{
    public const string Pending = "Pending", Confirmed = "Confirmed", Cancelled = "Cancelled";
}

public sealed class OrderStore(NpgsqlDataSource db)
{
    // The key lives in the row of the order: they cannot be saved one without the other, and the UNIQUE constraint picks
    // the winner of two simultaneous requests. The customer is part of it: nobody can ask for somebody else's order by guessing a key.
    public const string Schema = """
        CREATE TABLE IF NOT EXISTS orders (
            id uuid PRIMARY KEY, version int NOT NULL, customer_id text NOT NULL, status text NOT NULL, total numeric(18,0) NOT NULL, lines jsonb NOT NULL,
            placed_at timestamptz NOT NULL, idempotency_key text NOT NULL, request_fingerprint bytea NOT NULL,
            UNIQUE (customer_id, idempotency_key));
        ALTER TABLE orders ADD COLUMN IF NOT EXISTS installment_months int NOT NULL DEFAULT 0;   -- since Module 2, Lab 15

        -- Since Module 4, Lab 21: when the customer knew, and whether this order has been counted for the promise. Orders from before that
        -- count as judged: nobody knows when they were settled, and thousands of "late" ones in one minute would wake somebody up.
        ALTER TABLE orders ADD COLUMN IF NOT EXISTS settled_at timestamptz;
        ALTER TABLE orders ADD COLUMN IF NOT EXISTS judged boolean NOT NULL DEFAULT true;
        ALTER TABLE orders ALTER COLUMN judged SET DEFAULT false;
        CREATE INDEX IF NOT EXISTS orders_not_judged ON orders (placed_at) WHERE NOT judged AND installment_months = 0;
        """;

    private const string Columns = "id, version, customer_id, status, total, lines::text, placed_at, request_fingerprint, installment_months";

    /// <summary>False when the key is taken. A second request at the same moment waits here until the first has committed.</summary>
    public static async Task<bool> InsertAsync(NpgsqlTransaction tx, Order order, IdempotencyKey key, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("""
            INSERT INTO orders (id, version, customer_id, status, total, lines, placed_at, idempotency_key, request_fingerprint, installment_months)
            VALUES ($1, $2, $3, $4, $5, $6::jsonb, $7, $8, $9, $10) ON CONFLICT DO NOTHING
            """, tx.Connection, tx);
        foreach (var value in (object[])[order.Id, order.Version, order.CustomerId, order.Status, order.Total,
            JsonSerializer.Serialize(order.Lines), order.PlacedAt, key.Value, key.Fingerprint, order.InstallmentMonths]) command.Parameters.AddWithValue(value);
        return await command.ExecuteNonQueryAsync(ct) == 1;
    }

    /// <summary>Pending → Confirmed or Cancelled, once. Returns the new version, or null when somebody has already done it.</summary>
    public static async Task<int?> SettleAsync(NpgsqlTransaction tx, Guid id, string status, DateTimeOffset at, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(
            "UPDATE orders SET status = $2, version = version + 1, settled_at = $3 WHERE id = $1 AND status = 'Pending' RETURNING version", tx.Connection, tx);
        command.Parameters.AddWithValue(id);
        command.Parameters.AddWithValue(status);
        command.Parameters.AddWithValue(at);
        return (int?)await command.ExecuteScalarAsync(ct);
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
        var lines = JsonSerializer.Deserialize<List<OrderLine>>(row.GetString(5))!;
        return (new Order(row.GetGuid(0), row.GetInt32(1), row.GetString(2), row.GetString(3), row.GetDecimal(4), lines,
                row.GetFieldValue<DateTimeOffset>(6), row.GetInt32(8)),
            row.GetFieldValue<byte[]>(7));
    }
}
