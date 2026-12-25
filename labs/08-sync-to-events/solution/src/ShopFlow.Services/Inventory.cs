using Npgsql;
using ShopFlow.Messaging;

namespace ShopFlow.Services;

public sealed record Reservation(Guid OrderId, IReadOnlyList<ReservedLine> Lines);
public sealed record ReservedLine(string Sku, int Quantity);

/// <summary>The one service a checkout waits for. Reserve and release may both be repeated without harm.</summary>
public sealed class Inventory(NpgsqlDataSource db)
{
    public const string Tables = """
        CREATE TABLE IF NOT EXISTS stock (sku text PRIMARY KEY, available int NOT NULL CHECK (available >= 0));
        CREATE TABLE IF NOT EXISTS reservations (order_id uuid, sku text, quantity int NOT NULL, PRIMARY KEY (order_id, sku));
        INSERT INTO stock SELECT 'SKU-' || lpad(n::text, 3, '0'), CASE WHEN n = 200 THEN 0 ELSE 1000000 END FROM generate_series(1, 200) n ON CONFLICT DO NOTHING;
        """;

    public async Task<bool> ReserveAsync(Reservation reservation)
    {
        await using var connection = await db.OpenConnectionAsync();
        await using var tx = await connection.BeginTransactionAsync();
        foreach (var line in reservation.Lines.OrderBy(l => l.Sku, StringComparer.Ordinal))   // same order everywhere: no deadlock
        {
            await using var insert = tx.Command("INSERT INTO reservations VALUES ($1, $2, $3) ON CONFLICT DO NOTHING", reservation.OrderId, line.Sku, line.Quantity);
            if (await insert.ExecuteNonQueryAsync() == 0) return true;   // this order already has its stock
            await using var take = tx.Command("UPDATE stock SET available = available - $2 WHERE sku = $1 AND available >= $2", line.Sku, line.Quantity);
            if (await take.ExecuteNonQueryAsync() == 0) return false;    // all lines or none: leaving rolls back
        }
        await tx.CommitAsync();
        return true;
    }

    public Task ReleaseAsync(Guid orderId) => db.ExecuteAsync("""
        WITH gone AS (DELETE FROM reservations WHERE order_id = $1 RETURNING sku, quantity)
        UPDATE stock SET available = available + gone.quantity FROM gone WHERE stock.sku = gone.sku
        """, orderId);

    public Task<int> AvailableAsync(string sku) => db.ScalarAsync<int>("SELECT available FROM stock WHERE sku = $1", sku);
}

public sealed class OrderCancelledHandler(Inventory inventory)
{
    public Task Handle(OrderCancelled cancelled) => inventory.ReleaseAsync(cancelled.OrderId);
}
