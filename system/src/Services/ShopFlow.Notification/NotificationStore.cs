using Npgsql;

namespace ShopFlow.Notification;

public sealed record Notification(Guid OrderId, string Kind, string CustomerId, string Text);

/// <summary>What was sent. The primary key is what makes a repeated event harmless.</summary>
public sealed class NotificationStore(NpgsqlDataSource db)
{
    public const string Schema = """
        CREATE TABLE IF NOT EXISTS notifications (
            order_id uuid NOT NULL, kind text NOT NULL, customer_id text NOT NULL, text text NOT NULL,
            sent_at timestamptz NOT NULL DEFAULT now(), PRIMARY KEY (order_id, kind));
        """;

    /// <summary>False when this customer was already told. A real mail provider must get orderId + kind as its idempotency key as well.</summary>
    public async Task<bool> SendOnceAsync(Notification message, CancellationToken ct)
    {
        await using var command = db.CreateCommand(
            "INSERT INTO notifications (order_id, kind, customer_id, text) VALUES ($1, $2, $3, $4) ON CONFLICT DO NOTHING");
        command.Parameters.AddWithValue(message.OrderId);
        command.Parameters.AddWithValue(message.Kind);
        command.Parameters.AddWithValue(message.CustomerId);
        command.Parameters.AddWithValue(message.Text);
        return await command.ExecuteNonQueryAsync(ct) == 1;
    }

    public async Task<IReadOnlyList<Notification>> ListAsync(Guid orderId, CancellationToken ct)
    {
        await using var command = db.CreateCommand("SELECT order_id, kind, customer_id, text FROM notifications WHERE order_id = $1 ORDER BY sent_at");
        command.Parameters.AddWithValue(orderId);
        await using var row = await command.ExecuteReaderAsync(ct);
        var sent = new List<Notification>();
        while (await row.ReadAsync(ct)) sent.Add(new Notification(row.GetGuid(0), row.GetString(1), row.GetString(2), row.GetString(3)));
        return sent;
    }
}
