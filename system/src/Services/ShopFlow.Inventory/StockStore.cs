using Npgsql;
using ShopFlow.ServiceDefaults.Telemetry;

namespace ShopFlow.Inventory;

public sealed record StockLine(string Sku, int Quantity);
public sealed record Reservation(IReadOnlyList<StockLine> Lines);
public sealed record StockLevel(string Sku, int Available);

/// <summary>Reserve and release can both be repeated without harm: one row per order remembers what already happened.</summary>
public sealed class StockStore(NpgsqlDataSource db)
{
    public const string Schema = """
        CREATE TABLE IF NOT EXISTS stock (sku text PRIMARY KEY, available int NOT NULL CHECK (available >= 0));
        CREATE TABLE IF NOT EXISTS reservations (
            order_id uuid PRIMARY KEY, skus text[] NOT NULL, quantities int[] NOT NULL, released boolean NOT NULL DEFAULT false);
        INSERT INTO stock VALUES ('PHONE', 100), ('CASE', 1000), ('CHARGER', 500) ON CONFLICT DO NOTHING;
        """;

    public async Task<IReadOnlyList<StockLevel>> LevelsAsync(string[] skus, CancellationToken ct)
    {
        await using var command = db.CreateCommand("SELECT sku, available FROM stock WHERE sku = ANY($1) ORDER BY sku");
        command.Parameters.AddWithValue(skus);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var levels = new List<StockLevel>();
        while (await reader.ReadAsync(ct)) levels.Add(new StockLevel(reader.GetString(0), reader.GetInt32(1)));
        return levels;
    }

    /// <summary>All lines or none. False: not enough stock, or this order was already cancelled.</summary>
    public async Task<bool> ReserveAsync(Guid orderId, IReadOnlyList<StockLine> lines, CancellationToken ct)
    {
        ServiceTelemetry.ThisIsAbout(orderId);
        await using var connection = await db.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);

        await using var insert = new NpgsqlCommand(
            "INSERT INTO reservations (order_id, skus, quantities) VALUES ($1, $2, $3) ON CONFLICT DO NOTHING", connection, transaction);
        insert.Parameters.AddWithValue(orderId);
        insert.Parameters.AddWithValue(lines.Select(l => l.Sku).ToArray());
        insert.Parameters.AddWithValue(lines.Select(l => l.Quantity).ToArray());
        if (await insert.ExecuteNonQueryAsync(ct) == 0)
        {
            await using var earlier = new NpgsqlCommand("SELECT NOT released FROM reservations WHERE order_id = $1", connection, transaction);
            earlier.Parameters.AddWithValue(orderId);
            return (bool)(await earlier.ExecuteScalarAsync(ct))!;
        }

        foreach (var line in lines.OrderBy(l => l.Sku, StringComparer.Ordinal))   // the same order everywhere: no deadlock
        {
            await using var take = new NpgsqlCommand(
                "UPDATE stock SET available = available - $2 WHERE sku = $1 AND available >= $2", connection, transaction);
            take.Parameters.AddWithValue(line.Sku);
            take.Parameters.AddWithValue(line.Quantity);
            if (await take.ExecuteNonQueryAsync(ct) == 0) return false;            // rolled back on dispose
        }
        await transaction.CommitAsync(ct);
        return true;
    }

    public async Task ReleaseAsync(Guid orderId, CancellationToken ct)
    {
        ServiceTelemetry.ThisIsAbout(orderId);
        await using var command = db.CreateCommand("""
            WITH released AS (UPDATE reservations SET released = true WHERE order_id = $1 AND NOT released RETURNING skus, quantities)
            UPDATE stock SET available = available + line.quantity
            FROM released, unnest(released.skus, released.quantities) AS line(sku, quantity) WHERE stock.sku = line.sku
            """);
        command.Parameters.AddWithValue(orderId);
        await command.ExecuteNonQueryAsync(ct);
    }
}
