using Npgsql;

namespace ShopFlow.Inventory;

public sealed record Reservation(string Sku, int Quantity);

public sealed class StockStore(NpgsqlDataSource db)
{
    public const string Schema = """
        CREATE TABLE IF NOT EXISTS stock (sku text PRIMARY KEY, available int NOT NULL CHECK (available >= 0));
        CREATE TABLE IF NOT EXISTS reservations (order_id uuid PRIMARY KEY, sku text NOT NULL, quantity int NOT NULL CHECK (quantity > 0));
        INSERT INTO stock VALUES ('PHONE', 100), ('CASE', 1000), ('CHARGER', 500) ON CONFLICT DO NOTHING;
        """;

    public async Task<int?> AvailableAsync(string sku, CancellationToken ct)
    {
        await using var command = db.CreateCommand("SELECT available FROM stock WHERE sku = $1");
        command.Parameters.AddWithValue(sku);
        return (int?)await command.ExecuteScalarAsync(ct);
    }

    public async Task<bool> ReserveAsync(Guid orderId, Reservation request, CancellationToken ct)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);

        await using var insert = new NpgsqlCommand(
            "INSERT INTO reservations VALUES ($1, $2, $3) ON CONFLICT DO NOTHING", connection, transaction);
        insert.Parameters.AddWithValue(orderId);
        insert.Parameters.AddWithValue(request.Sku);
        insert.Parameters.AddWithValue(request.Quantity);
        if (await insert.ExecuteNonQueryAsync(ct) == 0) return true;   // already reserved for this order

        await using var take = new NpgsqlCommand(
            "UPDATE stock SET available = available - $2 WHERE sku = $1 AND available >= $2", connection, transaction);
        take.Parameters.AddWithValue(request.Sku);
        take.Parameters.AddWithValue(request.Quantity);
        if (await take.ExecuteNonQueryAsync(ct) == 0) return false;    // rolled back on dispose

        await transaction.CommitAsync(ct);
        return true;
    }

    public async Task ReleaseAsync(Guid orderId, CancellationToken ct)
    {
        await using var command = db.CreateCommand("""
            WITH released AS (DELETE FROM reservations WHERE order_id = $1 RETURNING sku, quantity)
            UPDATE stock SET available = available + released.quantity FROM released WHERE stock.sku = released.sku
            """);
        command.Parameters.AddWithValue(orderId);
        await command.ExecuteNonQueryAsync(ct);
    }
}
