using Npgsql;

namespace ShopFlow.Checkout;

public sealed record PlaceOrder(string Customer, string Product, string Card);

public sealed record Pending(Guid Id, string Card, decimal Amount);

public interface IOrderStore
{
    Task<decimal?> PriceAsync(string product, CancellationToken ct);
    Task AddAsync(Guid id, PlaceOrder order, decimal amount, string status, CancellationToken ct);
    Task PaidAsync(Guid id, CancellationToken ct);
    Task<IReadOnlyList<Pending>> UnpaidAsync(TimeSpan olderThan, CancellationToken ct);
}

public sealed class PostgresOrders(NpgsqlDataSource db) : IOrderStore
{
    public async Task<decimal?> PriceAsync(string product, CancellationToken ct)
    {
        await using var select = Command("SELECT price FROM products WHERE id = $1", product);
        return (decimal?)await select.ExecuteScalarAsync(ct);
    }

    public async Task AddAsync(Guid id, PlaceOrder order, decimal amount, string status, CancellationToken ct)
    {
        // "card" is a token of the payment provider, such as tok_4242. The number of a card has no place in this database.
        await using var insert = Command("INSERT INTO orders (id, customer, product, card, amount, status) VALUES ($1, $2, $3, $4, $5, $6)", id, order.Customer, order.Product, order.Card, amount, status);
        await insert.ExecuteNonQueryAsync(ct);
    }

    public async Task PaidAsync(Guid id, CancellationToken ct)
    {
        await using var update = Command("UPDATE orders SET status = 'paid' WHERE id = $1", id);
        await update.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<Pending>> UnpaidAsync(TimeSpan olderThan, CancellationToken ct)
    {
        // The clock of the database decides what is old, for all pods the same one.
        await using var select = Command("SELECT id, card, amount FROM orders WHERE status = 'pending' AND created_at < now() - $1 ORDER BY created_at LIMIT 200", olderThan);
        await using var row = await select.ExecuteReaderAsync(ct);
        var found = new List<Pending>();
        while (await row.ReadAsync(ct)) found.Add(new(row.GetGuid(0), row.GetString(1), row.GetDecimal(2)));
        return found;
    }

    private NpgsqlCommand Command(string sql, params object[] values)
    {
        var command = db.CreateCommand(sql);
        foreach (var value in values) command.Parameters.Add(new() { Value = value });
        return command;
    }
}

public sealed class CreateTables(NpgsqlDataSource db, ILogger<CreateTables> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        for (; ; await Task.Delay(1000, stopping))
            try
            {
                // Two pods start at the same time, and CREATE TABLE IF NOT EXISTS is not safe then. The lock lets them go one after the other.
                await using var create = db.CreateCommand("""
                    BEGIN;
                    SELECT pg_advisory_xact_lock(32);
                    CREATE TABLE IF NOT EXISTS products (id text PRIMARY KEY, price numeric NOT NULL);
                    INSERT INTO products SELECT 'p' || n, n * 10 FROM generate_series(1, 20) n ON CONFLICT DO NOTHING;
                    CREATE TABLE IF NOT EXISTS orders (id uuid PRIMARY KEY, customer text NOT NULL, product text NOT NULL, card text NOT NULL, amount numeric NOT NULL, status text NOT NULL, created_at timestamptz NOT NULL DEFAULT now());
                    CREATE INDEX IF NOT EXISTS unpaid ON orders (created_at) WHERE status = 'pending';
                    COMMIT
                    """);
                await create.ExecuteNonQueryAsync(stopping);
                return;
            }
            catch (NpgsqlException problem) { log.LogWarning("The database is not there yet: {Problem}", problem.Message); }
    }
}
