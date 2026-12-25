using Npgsql;
using ShopFlow.Messaging;

namespace ShopFlow.Services;

public sealed record JournalStats(long Orders, long Rows, DateTimeOffset? LastAt);

/// <summary>What this service did for each order.</summary>
public sealed class Journal(NpgsqlDataSource db)
{
    public const string Tables = """
        CREATE TABLE IF NOT EXISTS journal (order_id uuid NOT NULL, customer_id text NOT NULL, result text NOT NULL,
            placed_at timestamptz NOT NULL, done_at timestamptz NOT NULL);
        """;

    // TODO Lab 08 (6): the same order can come twice, even in two different messages. Make the second one harmless:
    //   - let the TABLE allow one row per order (Tables above),
    //   - return false here when the row was already there, without an exception,
    //   - in OrderWork.DoAsync: do not even start the slow part for an order we know.
    public static async Task<bool> RecordOnceAsync(NpgsqlTransaction tx, OrderPlaced order, string result, CancellationToken ct)
    {
        await using var insert = tx.Command("""
            INSERT INTO journal (order_id, customer_id, result, placed_at, done_at) VALUES ($1, $2, $3, $4, $5)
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
        _ = journal;   // TODO Lab 08 (6)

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
