using Npgsql;

namespace ShopFlow.Ordering;

public enum OrderStatus { PendingPayment, Paid, Declined }

public sealed record Order(Guid Id, string Sku, decimal Total, OrderStatus Status);

public sealed class OrderStore(NpgsqlDataSource db)
{
    public const string Schema = """
        CREATE TABLE IF NOT EXISTS orders (
            id uuid PRIMARY KEY, sku text NOT NULL, total numeric(18,0) NOT NULL, status text NOT NULL,
            placed_at timestamptz NOT NULL DEFAULT now(), payment_tried_at timestamptz NOT NULL DEFAULT now());
        CREATE INDEX IF NOT EXISTS orders_pending ON orders (payment_tried_at) WHERE status = 'PendingPayment';
        """;

    public NpgsqlDataSource Database => db;

    /// <summary>Saves a new order, or returns the one that is already there: the same id twice is the same order.</summary>
    public async Task<Order> SaveAsync(Order order, CancellationToken ct)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        return await InsertAsync(connection, order, ct) ? order : (await FindAsync(connection, order.Id, ct))!;
    }

    public static async Task<bool> InsertAsync(NpgsqlConnection connection, Order order, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(
            "INSERT INTO orders (id, sku, total, status) VALUES ($1, $2, $3, $4) ON CONFLICT DO NOTHING", connection);
        command.Parameters.AddWithValue(order.Id);
        command.Parameters.AddWithValue(order.Sku);
        command.Parameters.AddWithValue(order.Total);
        command.Parameters.AddWithValue(order.Status.ToString());
        return await command.ExecuteNonQueryAsync(ct) == 1;
    }

    public async Task<Order?> FindAsync(Guid id, CancellationToken ct)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        return await FindAsync(connection, id, ct);
    }

    private static async Task<Order?> FindAsync(NpgsqlConnection connection, Guid id, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("SELECT id, sku, total, status FROM orders WHERE id = $1", connection);
        command.Parameters.AddWithValue(id);
        await using var reader = await command.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? Read(reader) : null;
    }

    /// <summary>A final status is never overwritten.</summary>
    public async Task FinishAsync(Guid id, OrderStatus status, CancellationToken ct)
    {
        await using var command = db.CreateCommand("UPDATE orders SET status = $2 WHERE id = $1 AND status = 'PendingPayment'");
        command.Parameters.AddWithValue(id);
        command.Parameters.AddWithValue(status.ToString());
        await command.ExecuteNonQueryAsync(ct);
    }

    public async Task<long> CountPendingAsync(CancellationToken ct)
    {
        await using var command = db.CreateCommand("SELECT count(*) FROM orders WHERE status = 'PendingPayment'");
        return (long)(await command.ExecuteScalarAsync(ct))!;
    }

    /// <summary>
    /// Pending orders that nobody has tried for <paramref name="untouched"/>, longest waiting first. Taking them moves them to
    /// the back of the line, so one order that always fails cannot block the others.
    /// </summary>
    public async Task<IReadOnlyList<Order>> TakePendingAsync(TimeSpan untouched, int count, CancellationToken ct)
    {
        await using var command = db.CreateCommand("""
            UPDATE orders SET payment_tried_at = now() WHERE id IN (
                SELECT id FROM orders WHERE status = 'PendingPayment' AND payment_tried_at <= now() - $1
                ORDER BY payment_tried_at LIMIT $2 FOR UPDATE SKIP LOCKED)
            RETURNING id, sku, total, status
            """);
        command.Parameters.AddWithValue(untouched);
        command.Parameters.AddWithValue(count);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var orders = new List<Order>();
        while (await reader.ReadAsync(ct)) orders.Add(Read(reader));
        return orders;
    }

    private static Order Read(NpgsqlDataReader reader) =>
        new(reader.GetGuid(0), reader.GetString(1), reader.GetDecimal(2), Enum.Parse<OrderStatus>(reader.GetString(3)));
}
