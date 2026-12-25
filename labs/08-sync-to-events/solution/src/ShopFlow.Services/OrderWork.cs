using Npgsql;
using ShopFlow.Messaging;

namespace ShopFlow.Services;

public sealed record JournalStats(long Orders, long Rows, DateTimeOffset? LastAt);

/// <summary>What this service did, one row per order. The PRIMARY KEY is what makes a duplicate harmless.</summary>
public sealed class Journal(NpgsqlDataSource db)
{
    public const string Tables = """
        CREATE TABLE IF NOT EXISTS journal (order_id uuid PRIMARY KEY, customer_id text NOT NULL, result text NOT NULL,
            placed_at timestamptz NOT NULL, done_at timestamptz NOT NULL);
        """;

    public async Task<bool> KnowsAsync(Guid orderId) => await db.ScalarAsync<bool>("SELECT true FROM journal WHERE order_id = $1", orderId);

    /// <summary>False when this order was already recorded. The envelope id is not enough: see DuplicateTests.</summary>
    public static async Task<bool> RecordOnceAsync(NpgsqlTransaction tx, OrderPlaced order, string result, CancellationToken ct)
    {
        await using var insert = tx.Command("""
            INSERT INTO journal (order_id, customer_id, result, placed_at, done_at) VALUES ($1, $2, $3, $4, $5) ON CONFLICT (order_id) DO NOTHING
            """, order.OrderId, order.CustomerId, result, order.PlacedAt.ToUniversalTime(), DateTimeOffset.UtcNow);
        return await insert.ExecuteNonQueryAsync(ct) == 1;
    }

    public async Task<JournalStats> StatsAsync()
    {
        await using var select = db.CreateCommand("SELECT count(DISTINCT order_id), count(*), max(done_at) FROM journal");
        await using var row = await select.ExecuteReaderAsync();
        await row.ReadAsync();
        return new JournalStats(row.GetInt64(0), row.GetInt64(1), row.IsDBNull(2) ? null : row.GetFieldValue<DateTimeOffset>(2));
    }
}

/// <summary>The work itself. It does not know whether an HTTP call or an event brought the order.</summary>
public sealed class OrderWork(Subscriber me, Journal journal, Outbox outbox)
{
    public async Task DoAsync(OrderPlaced order, CancellationToken ct)
    {
        if (await journal.KnowsAsync(order.OrderId)) return;

        // Outside any transaction. Two copies at the same moment can both get here, so a real card gateway or mail
        // provider must receive order.OrderId as its idempotency key.
        if (me.Delay > TimeSpan.Zero) await Task.Delay(me.Delay * SimulatedDelay.Scale, ct);

        var result = me.Result(order);
        await outbox.CommitAsync(async (tx, bus) =>
        {
            if (await Journal.RecordOnceAsync(tx, order, result, ct) && me.Role == "payment")
                await bus.PublishAsync(new PaymentSettled(order.OrderId, result == "approved", result == "approved" ? null : "card declined"));
        }, ct);
    }
}

public static class SimulatedDelay
{
    /// <summary>0 in tests and in the availability measurement, where the waiting would only cost time.</summary>
    public static double Scale { get; set; } = double.Parse(Environment.GetEnvironmentVariable("LAB_DELAY_SCALE") ?? "1", System.Globalization.CultureInfo.InvariantCulture);
}

public sealed class OrderPlacedHandler(OrderWork work)
{
    public Task Handle(OrderPlaced placed, CancellationToken ct) => work.DoAsync(placed, ct);
}
