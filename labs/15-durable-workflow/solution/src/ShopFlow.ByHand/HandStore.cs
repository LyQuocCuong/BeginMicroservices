using System.Text.Json;
using Npgsql;
using ShopFlow.Fulfilment;

namespace ShopFlow.ByHand;

public enum Step { Reserve, AskApproval, WaitApproval, CheckFraud, WaitBank, Charge, Book, WaitCarrier, MailShipped, UndoShipment, UndoCharge, UndoStock, MailRefused, Done, Refused }

/// <summary>The state of one process, spelled out column by column. Temporal derives all of this from the history.</summary>
public sealed record Row(FulfilmentOrder Order, Step Step, int Attempts, bool Reminded, DateTimeOffset? Deadline,
    bool? Approved, string? DecidedBy, string? Cancelled, string? Reason, string? Tracking, Guid Lease);

public sealed class HandStore(NpgsqlDataSource database)
{
    /// <summary>Longer than the slowest step. A crashed worker's row is picked up again after this time.</summary>
    public static readonly TimeSpan LeaseTime = TimeSpan.FromSeconds(10);

    public Task CreateSchemaAsync() => ExecuteAsync("""
        CREATE TABLE IF NOT EXISTS fulfilment (
            order_id text PRIMARY KEY, order_json jsonb NOT NULL, step text NOT NULL, attempts int NOT NULL DEFAULT 0,
            reminded boolean NOT NULL DEFAULT false, deadline timestamptz, approved boolean, decided_by text, cancelled text,
            reason text, tracking text, run_at timestamptz NOT NULL DEFAULT now(), wake boolean NOT NULL DEFAULT false,
            lease uuid, leased_until timestamptz);
        CREATE INDEX IF NOT EXISTS fulfilment_due ON fulfilment (run_at) WHERE step NOT IN ('Done', 'Refused');
        """);

    public Task StartAsync(FulfilmentOrder order) => ExecuteAsync(
        "INSERT INTO fulfilment (order_id, order_json, step) VALUES ($1, $2::jsonb, 'Reserve') ON CONFLICT DO NOTHING",
        order.OrderId, JsonSerializer.Serialize(order));

    public async Task<bool> DecideAsync(string orderId, Decision decision) => await ExecuteAsync(
        "UPDATE fulfilment SET approved = $2, decided_by = $3, run_at = now(), wake = true WHERE order_id = $1 AND step = 'WaitApproval' AND approved IS NULL",
        orderId, decision.Approved, decision.By) == 1;

    public Task CancelAsync(string orderId, string reason) => ExecuteAsync(
        "UPDATE fulfilment SET cancelled = coalesce(cancelled, $2), run_at = now(), wake = true WHERE order_id = $1 AND step NOT IN ('Done', 'Refused')", orderId, reason);

    /// <summary>Takes one due row. SKIP LOCKED: several workers never wait for each other.</summary>
    public async Task<Row?> ClaimAsync()
    {
        await using var command = Command("""
            UPDATE fulfilment SET lease = $1, leased_until = now() + $2, attempts = attempts + 1, wake = false
            WHERE order_id = (SELECT order_id FROM fulfilment
                              WHERE step NOT IN ('Done', 'Refused') AND run_at <= now() AND (leased_until IS NULL OR leased_until < now())
                              ORDER BY run_at FOR UPDATE SKIP LOCKED LIMIT 1)
            RETURNING *
            """, Guid.NewGuid(), LeaseTime);
        await using var reader = await command.ExecuteReaderAsync();
        return await reader.ReadAsync() ? Read(reader) : null;
    }

    /// <summary>
    /// Writes only when the lease is still ours: a worker that was asleep must not overwrite its successor (Lab 14).
    /// "wake": a decision came in while we were working, so look again at once instead of sleeping until run_at.
    /// </summary>
    public Task SaveAsync(Row row, TimeSpan delay) => ExecuteAsync("""
        UPDATE fulfilment SET step = $3, attempts = $4, reminded = $5, deadline = $6, reason = $7, tracking = $8,
            run_at = CASE WHEN wake THEN now() ELSE now() + $9 END, lease = NULL, leased_until = NULL
        WHERE order_id = $1 AND lease = $2
        """, row.Order.OrderId, row.Lease, row.Step.ToString(), row.Attempts, row.Reminded, (object?)row.Deadline ?? DBNull.Value,
        (object?)row.Reason ?? DBNull.Value, (object?)row.Tracking ?? DBNull.Value, delay);

    public async Task<Row?> FindAsync(string orderId)
    {
        await using var command = Command("SELECT * FROM fulfilment WHERE order_id = $1", orderId);
        await using var reader = await command.ExecuteReaderAsync();
        return await reader.ReadAsync() ? Read(reader) : null;
    }

    private static Row Read(NpgsqlDataReader r)
    {
        return new(JsonSerializer.Deserialize<FulfilmentOrder>(r.GetString(r.GetOrdinal("order_json")))!, Enum.Parse<Step>(r.GetString(r.GetOrdinal("step"))),
            (int)r["attempts"], (bool)r["reminded"], Value<DateTime>("deadline") is { } d ? new DateTimeOffset(d) : null,
            Value<bool>("approved"), Text("decided_by"), Text("cancelled"), Text("reason"), Text("tracking"), Value<Guid>("lease") ?? Guid.Empty);
        T? Value<T>(string column) where T : struct => r[column] is DBNull ? null : (T)r[column];
        string? Text(string column) => r[column] as string;
    }

    private NpgsqlCommand Command(string sql, params object[] values)
    {
        var command = database.CreateCommand(sql);
        foreach (var value in values) command.Parameters.Add(new() { Value = value });
        return command;
    }

    private async Task<int> ExecuteAsync(string sql, params object[] values)
    {
        await using var command = Command(sql, values);
        return await command.ExecuteNonQueryAsync();
    }
}
