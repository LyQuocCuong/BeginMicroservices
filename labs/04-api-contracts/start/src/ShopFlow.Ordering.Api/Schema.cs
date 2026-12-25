using Npgsql;

namespace ShopFlow.Ordering.Api;

public static class Schema
{
    public const string Sql = """
        CREATE TABLE IF NOT EXISTS orders (
            id uuid PRIMARY KEY, customer_id text NOT NULL, sku text NOT NULL, quantity int NOT NULL,
            total_amount numeric(18,2) NOT NULL, currency char(3) NOT NULL, status text NOT NULL,
            created_at timestamptz NOT NULL DEFAULT clock_timestamp());
        CREATE INDEX IF NOT EXISTS orders_by_customer ON orders (customer_id, created_at DESC, id DESC);

        -- TODO Lab 04 (6): one row per key, and the DATABASE must guarantee it. Which columns identify a key? (Two customers
        --                  may send the same one, and nobody may read somebody else's stored response.)
        --                  Tables that exist already are not changed: docker compose down -v, then up again.
        CREATE TABLE IF NOT EXISTS idempotency_keys (
            customer_id text NOT NULL, key text NOT NULL, fingerprint bytea NOT NULL,
            status int, content_type text, location text, body bytea,
            created_at timestamptz NOT NULL DEFAULT now());
        CREATE INDEX IF NOT EXISTS idempotency_keys_by_age ON idempotency_keys (created_at);

        -- For Break & Fix only: what "check, then write" uses. Nothing here stops a second row with the same key.
        CREATE TABLE IF NOT EXISTS seen_requests (
            customer_id text NOT NULL, key text NOT NULL, fingerprint bytea NOT NULL,
            status int, content_type text, location text, body bytea);
        CREATE INDEX IF NOT EXISTS seen_requests_by_key ON seen_requests (customer_id, key);
        """;
}

/// <summary>Creates the tables, then removes expired keys once an hour. A real system runs migrations in its pipeline.</summary>
public sealed class DatabaseSetup(NpgsqlDataSource db, IdempotencyOptions options, ILogger<DatabaseSetup> log) : BackgroundService
{
    public override async Task StartAsync(CancellationToken ct)
    {
        // Look first: CREATE INDEX IF NOT EXISTS locks the table even when there is nothing to do, and a second instance
        // that starts under load would then deadlock with the orders of the first.
        await using (var look = db.CreateCommand("SELECT to_regclass('seen_requests') IS NOT NULL"))
            if (await look.ExecuteScalarAsync(ct) is false)
            {
                await using var create = db.CreateCommand(Schema.Sql);
                await create.ExecuteNonQueryAsync(ct);
            }
        await base.StartAsync(ct);
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        do
        {
            try { await PurgeAsync(ct); }
            catch (NpgsqlException e) { log.LogWarning(e, "Purging expired idempotency keys failed; trying again in an hour"); }
        }
        while (await timer.WaitForNextTickAsync(ct));
    }

    public async Task<int> PurgeAsync(CancellationToken ct)
    {
        await using var purge = db.CreateCommand("DELETE FROM idempotency_keys WHERE created_at < now() - $1");
        purge.Parameters.Add(new() { Value = options.KeepFor });
        return await purge.ExecuteNonQueryAsync(ct);
    }
}
