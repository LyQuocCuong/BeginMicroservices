using Npgsql;
using NpgsqlTypes;

namespace ShopFlow.Payment;

public sealed record Payment(Guid OrderId, decimal Amount, bool Approved, string? Receipt);

public sealed class PaymentStore(NpgsqlDataSource db)
{
    public const string Schema = """
        CREATE TABLE IF NOT EXISTS payments (
            order_id uuid PRIMARY KEY, amount numeric(18,0) NOT NULL, approved boolean NOT NULL, receipt text,
            settled_at timestamptz NOT NULL DEFAULT now());
        """;

    public async Task<Payment?> FindAsync(Guid orderId, CancellationToken ct)
    {
        await using var command = db.CreateCommand("SELECT order_id, amount, approved, receipt FROM payments WHERE order_id = $1");
        command.Parameters.AddWithValue(orderId);
        await using var row = await command.ExecuteReaderAsync(ct);
        return await row.ReadAsync(ct)
            ? new Payment(row.GetGuid(0), row.GetDecimal(1), row.GetBoolean(2), row.IsDBNull(3) ? null : row.GetString(3))
            : null;
    }

    /// <summary>False when this order was already settled: two copies of one event may get here together.</summary>
    public static async Task<bool> InsertAsync(NpgsqlTransaction tx, Payment payment, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(
            "INSERT INTO payments (order_id, amount, approved, receipt) VALUES ($1, $2, $3, $4) ON CONFLICT DO NOTHING", tx.Connection, tx);
        command.Parameters.AddWithValue(payment.OrderId);
        command.Parameters.AddWithValue(payment.Amount);
        command.Parameters.AddWithValue(payment.Approved);
        command.Parameters.Add(new() { Value = (object?)payment.Receipt ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        return await command.ExecuteNonQueryAsync(ct) == 1;
    }
}
