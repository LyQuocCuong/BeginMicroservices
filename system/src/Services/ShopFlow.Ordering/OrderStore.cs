using Npgsql;

namespace ShopFlow.Ordering;

public sealed record Order(Guid Id, string Sku, int Quantity, decimal Total);

public sealed class OrderStore(NpgsqlDataSource db)
{
    public const string Schema = """
        CREATE TABLE IF NOT EXISTS orders (
            id uuid PRIMARY KEY, sku text NOT NULL, quantity int NOT NULL, total numeric(18,0) NOT NULL,
            placed_at timestamptz NOT NULL DEFAULT now());
        """;

    public async Task AddAsync(Order order, CancellationToken ct)
    {
        await using var command = db.CreateCommand("INSERT INTO orders (id, sku, quantity, total) VALUES ($1, $2, $3, $4)");
        command.Parameters.AddWithValue(order.Id);
        command.Parameters.AddWithValue(order.Sku);
        command.Parameters.AddWithValue(order.Quantity);
        command.Parameters.AddWithValue(order.Total);
        await command.ExecuteNonQueryAsync(ct);
    }

    public async Task<Order?> FindAsync(Guid id, CancellationToken ct)
    {
        await using var command = db.CreateCommand("SELECT id, sku, quantity, total FROM orders WHERE id = $1");
        command.Parameters.AddWithValue(id);
        await using var reader = await command.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? new Order(reader.GetGuid(0), reader.GetString(1), reader.GetInt32(2), reader.GetDecimal(3)) : null;
    }
}
