using Npgsql;

namespace ShopFlow.Payment;

public sealed record Payment(Guid OrderId, decimal Amount, string Receipt);

public sealed class PaymentStore(NpgsqlDataSource db)
{
    public const string Schema = """
        CREATE TABLE IF NOT EXISTS payments (
            order_id uuid PRIMARY KEY, amount numeric(18,0) NOT NULL, receipt text NOT NULL, charged_at timestamptz NOT NULL DEFAULT now());
        """;

    public async Task<Payment?> FindAsync(Guid orderId, CancellationToken ct)
    {
        await using var command = db.CreateCommand("SELECT order_id, amount, receipt FROM payments WHERE order_id = $1");
        command.Parameters.AddWithValue(orderId);
        await using var reader = await command.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? new Payment(reader.GetGuid(0), reader.GetDecimal(1), reader.GetString(2)) : null;
    }

    /// <summary>Two attempts for one order may finish together; they carry the same receipt, so the second one changes nothing.</summary>
    public async Task AddAsync(Payment payment, CancellationToken ct)
    {
        await using var command = db.CreateCommand("INSERT INTO payments (order_id, amount, receipt) VALUES ($1, $2, $3) ON CONFLICT DO NOTHING");
        command.Parameters.AddWithValue(payment.OrderId);
        command.Parameters.AddWithValue(payment.Amount);
        command.Parameters.AddWithValue(payment.Receipt);
        await command.ExecuteNonQueryAsync(ct);
    }
}
