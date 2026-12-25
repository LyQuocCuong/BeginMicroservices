using System.Text.Json;
using Npgsql;
using ShopFlow.Messaging;

namespace ShopFlow.Ordering;

public sealed record CheckoutLine(string Sku, int Quantity);
public sealed record CheckoutRequest(Guid OrderId, string CustomerId, IReadOnlyList<CheckoutLine> Lines);

public sealed record OrderLine(string Sku, int Quantity, decimal UnitPrice);
public sealed record Order(Guid Id, string CustomerId, string Status, decimal Total, IReadOnlyList<OrderLine> Lines,
    DateTimeOffset PlacedAt, DateTimeOffset PricesAsOf)
{
    public const string Pending = "Pending", Paid = "Paid", Cancelled = "Cancelled";
}

public sealed class OrderStore(NpgsqlDataSource db)
{
    public const string Tables = """
        CREATE TABLE IF NOT EXISTS orders (id uuid PRIMARY KEY, customer_id text NOT NULL, status text NOT NULL, total numeric NOT NULL,
            lines jsonb NOT NULL, placed_at timestamptz NOT NULL, prices_as_of timestamptz NOT NULL);
        """;

    /// <summary>False when the order was already there: the client repeated its request.</summary>
    public static async Task<bool> InsertAsync(NpgsqlTransaction tx, Order order, CancellationToken ct)
    {
        await using var insert = tx.Command("""
            INSERT INTO orders (id, customer_id, status, total, lines, placed_at, prices_as_of)
            VALUES ($1, $2, $3, $4, $5::jsonb, $6, $7) ON CONFLICT (id) DO NOTHING
            """, order.Id, order.CustomerId, order.Status, order.Total, JsonSerializer.Serialize(order.Lines, ShopFlowMessaging.Json),
            order.PlacedAt, order.PricesAsOf);
        return await insert.ExecuteNonQueryAsync(ct) == 1;
    }

    /// <summary>Pending -> Paid or Cancelled, once. False when somebody was here before.</summary>
    public static async Task<bool> SettleAsync(NpgsqlTransaction tx, Guid id, string status)
    {
        await using var update = tx.Command("UPDATE orders SET status = $2 WHERE id = $1 AND status = 'Pending'", id, status);
        return await update.ExecuteNonQueryAsync() == 1;
    }

    public async Task<Order?> FindAsync(Guid id, CancellationToken ct = default)
    {
        await using var select = db.CreateCommand("SELECT customer_id, status, total, lines::text, placed_at, prices_as_of FROM orders WHERE id = $1");
        select.Parameters.Add(new() { Value = id });
        await using var row = await select.ExecuteReaderAsync(ct);
        return await row.ReadAsync(ct)
            ? new Order(id, row.GetString(0), row.GetString(1), row.GetDecimal(2),
                JsonSerializer.Deserialize<List<OrderLine>>(row.GetString(3), ShopFlowMessaging.Json)!,
                row.GetFieldValue<DateTimeOffset>(4), row.GetFieldValue<DateTimeOffset>(5))
            : null;
    }
}
