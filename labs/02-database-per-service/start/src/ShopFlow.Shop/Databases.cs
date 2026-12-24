using Npgsql;

namespace ShopFlow.Shop;

/// <summary>
/// The shared database everybody grew up with ("shopflow") and the one Inventory is moving to ("inventory").
/// Three pools, not two: a write holds a GATE connection while it needs a DATA connection. With one shared pool,
/// enough concurrent writes would each hold a gate and wait for each other's data connection forever.
/// </summary>
public sealed class Databases : IAsyncDisposable
{
    public const string DefaultServer = "Host=localhost;Port=5434;Username=shopflow;Password=shopflow_dev";

    public NpgsqlDataSource Gate { get; }
    public NpgsqlDataSource Old { get; }
    public NpgsqlDataSource New { get; }

    public Databases(string server = DefaultServer, int poolSize = 25)
    {
        string For(string database) => new NpgsqlConnectionStringBuilder(server) { Database = database, MaxPoolSize = poolSize }.ConnectionString;
        Gate = NpgsqlDataSource.Create(For("shopflow") + ";Application Name=gate");
        Old = NpgsqlDataSource.Create(For("shopflow"));
        New = NpgsqlDataSource.Create(For("inventory"));
    }

    /// <summary>Drops the lab's tables and starts again: everything in the shared database, the new one empty.</summary>
    public async Task ResetAsync(int skus = 20_000, int orders = 200_000, CancellationToken ct = default)
    {
        await using (var check = Old.CreateCommand("SELECT 1 FROM pg_database WHERE datname = 'inventory'"))
            if (await check.ExecuteScalarAsync(ct) is null)
                await Old.ExecuteAsync("CREATE DATABASE inventory", ct);

        await Old.ExecuteAsync($"""
            DROP SCHEMA IF EXISTS inventory CASCADE;
            DROP SCHEMA IF EXISTS ordering CASCADE;
            DROP TABLE IF EXISTS migration_state;
            CREATE TABLE migration_state (id int PRIMARY KEY CHECK (id = 1), phase text NOT NULL, changed_at timestamptz NOT NULL DEFAULT now());
            INSERT INTO migration_state VALUES (1, 'OldOnly');
            CREATE SCHEMA ordering;
            CREATE TABLE ordering.orders (order_id uuid PRIMARY KEY, sku text NOT NULL, quantity int NOT NULL, created_at timestamptz NOT NULL DEFAULT now());
            {StockStore.Schema}
            INSERT INTO inventory.stock (sku, on_hand, reserved, version)
                SELECT 'SKU-' || lpad(n::text, 6, '0'), 100000, 0, 1 FROM generate_series(1, {skus}) n;
            INSERT INTO ordering.orders (order_id, sku, quantity, created_at)
                SELECT gen_random_uuid(), 'SKU-' || lpad((1 + n % {skus})::text, 6, '0'), 1 + n % 3, now() - n * interval '10 seconds'
                FROM generate_series(1, {orders}) n;
            INSERT INTO inventory.reservations (order_id, sku, quantity) SELECT order_id, sku, quantity FROM ordering.orders;
            UPDATE inventory.stock s SET reserved = r.total, version = 1 + r.n
                FROM (SELECT sku, sum(quantity) total, count(*) n FROM inventory.reservations GROUP BY sku) r WHERE r.sku = s.sku;
            ANALYZE;
            """, ct);
        await New.ExecuteAsync($"DROP SCHEMA IF EXISTS inventory CASCADE; {StockStore.Schema}", ct);
    }

    public async ValueTask DisposeAsync()
    {
        await Gate.DisposeAsync();
        await Old.DisposeAsync();
        await New.DisposeAsync();
    }
}

internal static class NpgsqlExtensions
{
    public static async Task<int> ExecuteAsync(this NpgsqlDataSource db, string sql, CancellationToken ct = default)
    {
        await using var command = db.CreateCommand(sql);
        command.CommandTimeout = 120;
        return await command.ExecuteNonQueryAsync(ct);
    }
}
