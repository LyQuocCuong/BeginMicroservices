using Npgsql;
using ShopFlow.ServiceDefaults;

namespace ShopFlow.Ordering;

public sealed class CheckoutExpiredException() : Exception("The goods of this checkout have been given back");

/// <summary>
/// The intention is written down before the stock is taken (Lab 32). If we die in between, or the customer never comes back after a timeout,
/// this row is the only one who knows that Inventory may still hold something for an order that does not exist.
/// A row lives for some milliseconds. Whatever is still here after <see cref="Patience"/> was abandoned.
/// </summary>
public sealed class Checkouts(NpgsqlDataSource db, TimeProvider clock)
{
    public const string Schema = """
        CREATE TABLE IF NOT EXISTS checkouts (order_id uuid PRIMARY KEY, started_at timestamptz NOT NULL, abandoned boolean NOT NULL DEFAULT false);
        """;

    /// <summary>Much longer than a request can last, and long enough for a customer who repeats it.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromMinutes(15);

    /// <summary>False: this checkout is just being cleared away.</summary>
    public async Task<bool> BeginAsync(Guid orderId, CancellationToken ct) => await RunAsync("""
        INSERT INTO checkouts (order_id, started_at) VALUES ($1, $2)
        ON CONFLICT (order_id) DO UPDATE SET started_at = excluded.started_at WHERE NOT checkouts.abandoned
        """, ct, orderId, clock.GetUtcNow()) == 1;

    /// <summary>In the transaction that saves the order: from now on the order speaks for its goods. Throws when they have been given back.</summary>
    public static async Task EndAsync(NpgsqlTransaction tx, Guid orderId, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("DELETE FROM checkouts WHERE order_id = $1 AND NOT abandoned", tx.Connection, tx);
        command.Parameters.AddWithValue(orderId);
        if (await command.ExecuteNonQueryAsync(ct) == 0) throw new CheckoutExpiredException();
    }

    /// <summary>Nothing is reserved for this one any more, or another request has made the order.</summary>
    public Task ForgetAsync(Guid orderId, CancellationToken ct) => RunAsync("DELETE FROM checkouts WHERE order_id = $1", ct, orderId);

    /// <summary>
    /// Marks them first, and that is the decision: after it, <see cref="EndAsync"/> refuses to make an order of it. A customer who comes
    /// back at this very second gets either his order or his goods released, never both.
    /// </summary>
    public async Task<IReadOnlyList<Guid>> AbandonAsync(CancellationToken ct)
    {
        var limit = clock.GetUtcNow() - Patience;
        // Two requests with one key: the second one may have left a row although the order exists. Its goods are sold.
        await RunAsync("DELETE FROM checkouts c USING orders o WHERE o.id = c.order_id AND c.started_at < $1", ct, limit);
        await using var mark = db.CreateCommand("""
            UPDATE checkouts SET abandoned = true
            WHERE order_id IN (SELECT order_id FROM checkouts c WHERE (abandoned OR started_at < $1) AND NOT EXISTS (SELECT 1 FROM orders o WHERE o.id = c.order_id)
                               LIMIT 100 FOR UPDATE SKIP LOCKED)
            RETURNING order_id
            """);
        mark.Parameters.AddWithValue(limit);
        var found = new List<Guid>();
        await using var rows = await mark.ExecuteReaderAsync(ct);
        while (await rows.ReadAsync(ct)) found.Add(rows.GetGuid(0));
        return found;
    }

    private async Task<int> RunAsync(string sql, CancellationToken ct, params object[] values)
    {
        await using var command = db.CreateCommand(sql);
        foreach (var value in values) command.Parameters.AddWithValue(value);
        return await command.ExecuteNonQueryAsync(ct);
    }
}

/// <summary>Gives the goods of abandoned checkouts back. Every pod does it; releasing twice is harmless.</summary>
public sealed class AbandonedCheckouts(Checkouts checkouts, IServiceScopeFactory scopes, TimeProvider clock, ILogger<AbandonedCheckouts> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await ReleaseAsync(stoppingToken); }
            // Inventory or the database is away. The rows stay marked, and the next round begins with them.
            catch (Exception ex) when (ex is NpgsqlException or TimeoutException || ex.IsUnavailable(stoppingToken))
            {
                log.LogWarning("Abandoned checkouts have to wait: {Reason}", ex.Message);
            }
            await Task.Delay(TimeSpan.FromMinutes(1), clock, stoppingToken);
        }
    }

    public async Task<int> ReleaseAsync(CancellationToken ct)
    {
        var abandoned = await checkouts.AbandonAsync(ct);
        if (abandoned.Count == 0) return 0;
        using var scope = scopes.CreateScope();
        var inventory = scope.ServiceProvider.GetRequiredService<InventoryClient>();
        foreach (var orderId in abandoned)
        {
            await inventory.ReleaseAsync(orderId, ct);      // no database connection is held meanwhile
            await checkouts.ForgetAsync(orderId, ct);
            log.LogInformation("Nobody finished the checkout of {OrderId}: its goods are for sale again", orderId);
        }
        return abandoned.Count;
    }
}
