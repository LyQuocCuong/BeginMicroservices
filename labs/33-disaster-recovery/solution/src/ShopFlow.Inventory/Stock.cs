using Npgsql;

namespace ShopFlow.Inventory;

public sealed record OrderPlaced(Guid Id, string Product, int Quantity, DateTimeOffset OrderedAt);
public sealed record Receipt(string Product, int Quantity, string By, DateTimeOffset? At);
public sealed record Reservation(Guid Id, string Product, int Quantity, DateTimeOffset OrderedAt);

/// <summary>A batch of one partition. From = the event that we have waited for, Next = the one that we wait for afterwards.</summary>
public sealed record Batch(int Partition, long From, long Next, IReadOnlyList<OrderPlaced> Orders);

public sealed partial class Stock(NpgsqlDataSource db, ILogger<Stock> log)
{
    public async Task CreateTablesAsync(CancellationToken ct)
    {
        await using var create = db.CreateCommand("""
            BEGIN;
            SELECT pg_advisory_xact_lock(33);
            CREATE TABLE IF NOT EXISTS products (id text PRIMARY KEY, on_hand bigint NOT NULL);
            INSERT INTO products SELECT 'p' || n, 1000000 FROM generate_series(1, 20) n WHERE NOT EXISTS (SELECT FROM pg_tables WHERE tablename = 'reservations');
            CREATE TABLE IF NOT EXISTS reservations (order_id uuid PRIMARY KEY, product text NOT NULL REFERENCES products ON DELETE CASCADE, quantity int NOT NULL, ordered_at timestamptz NOT NULL);
            CREATE INDEX IF NOT EXISTS reservations_time ON reservations (ordered_at);
            CREATE INDEX IF NOT EXISTS reservations_product ON reservations (product);
            CREATE TABLE IF NOT EXISTS receipts (id uuid PRIMARY KEY, product text NOT NULL REFERENCES products ON DELETE CASCADE, quantity int NOT NULL, received_by text NOT NULL, received_at timestamptz NOT NULL);
            CREATE INDEX IF NOT EXISTS receipts_product ON receipts (product);
            CREATE TABLE IF NOT EXISTS positions (partition int PRIMARY KEY, next_offset bigint NOT NULL);
            CREATE TABLE IF NOT EXISTS corrections (id bigserial PRIMARY KEY, at timestamptz NOT NULL DEFAULT now(), ticket text NOT NULL, approved_by text NOT NULL, what text NOT NULL, subject text NOT NULL, before text, after text NOT NULL);
            CREATE OR REPLACE FUNCTION refuse() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'The list of corrections can only grow'; END $$;
            CREATE OR REPLACE TRIGGER only_grow BEFORE UPDATE OR DELETE ON corrections FOR EACH STATEMENT EXECUTE FUNCTION refuse();
            COMMIT
            """);
        await create.ExecuteNonQueryAsync(ct);
    }

    /// <summary>Where to go on in Kafka. The answer comes from the same database as the stock, so a restored database knows by itself what it has missed.</summary>
    public long NextOffset(int partition)
    {
        using var insert = db.CreateCommand("INSERT INTO positions VALUES ($1, 0) ON CONFLICT DO NOTHING").With(partition);
        insert.ExecuteNonQuery();
        using var select = db.CreateCommand("SELECT next_offset FROM positions WHERE partition = $1").With(partition);
        return (long)select.ExecuteScalar()!;
    }

    public async Task ReserveAsync(Batch batch)
    {
        await using var connection = await db.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        // The position and the stock change together or not at all. If somebody else has moved it, this pod is not responsible any more.
        await using var move = new NpgsqlCommand("UPDATE positions SET next_offset = $3 WHERE partition = $1 AND next_offset = $2", connection).With(batch.Partition, batch.From, batch.Next);
        if (await move.ExecuteNonQueryAsync() == 0) throw new PositionMovedException(batch.Partition);
        var known = await ReserveAsync(connection, batch.Orders);
        if (known < batch.Orders.Count) log.LogWarning("{Count} orders are for products that do not exist. They are skipped.", batch.Orders.Count - known);
        await transaction.CommitAsync();
    }

    // An order that is there already changes nothing, so the same event may come twice. Returns how many orders have a known product.
    private static async Task<long> ReserveAsync(NpgsqlConnection connection, IReadOnlyList<OrderPlaced> orders)
    {
        await using var reserve = new NpgsqlCommand("""
            WITH known AS (SELECT o.* FROM unnest($1, $2, $3, $4) o (id, product, quantity, ordered_at) JOIN products p ON p.id = o.product),
                 added AS (INSERT INTO reservations SELECT * FROM known ON CONFLICT DO NOTHING RETURNING product, quantity),
                 taken AS (UPDATE products p SET on_hand = on_hand - a.quantity FROM (SELECT product, sum(quantity) quantity FROM added GROUP BY product) a WHERE p.id = a.product)
            SELECT count(*) FROM known
            """, connection).With(orders.Select(o => o.Id).ToArray(), orders.Select(o => o.Product).ToArray(), orders.Select(o => o.Quantity).ToArray(), orders.Select(o => o.OrderedAt.ToUniversalTime()).ToArray());
        return (long)(await reserve.ExecuteScalarAsync())!;
    }

    public async Task ReceiveAsync(Guid id, Receipt receipt)
    {
        await using var connection = await db.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var product = new NpgsqlCommand("INSERT INTO products VALUES ($1, 0) ON CONFLICT DO NOTHING", connection).With(receipt.Product);
        await product.ExecuteNonQueryAsync();
        await using var insert = new NpgsqlCommand("INSERT INTO receipts VALUES ($1, $2, $3, $4, $5) ON CONFLICT DO NOTHING", connection).With(id, receipt.Product, receipt.Quantity, receipt.By, (receipt.At ?? DateTimeOffset.UtcNow).ToUniversalTime());
        if (await insert.ExecuteNonQueryAsync() == 0) return;
        await using var add = new NpgsqlCommand("UPDATE products SET on_hand = on_hand + $2 WHERE id = $1", connection).With(receipt.Product, receipt.Quantity);
        await add.ExecuteNonQueryAsync();
        await transaction.CommitAsync();
    }

    public async Task<long?> OnHandAsync(string product, CancellationToken ct)
    {
        await using var select = db.CreateCommand("SELECT on_hand FROM products WHERE id = $1").With(product);
        return (long?)await select.ExecuteScalarAsync(ct);
    }

    public async Task<IReadOnlyList<Reservation>> BooksAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken ct)
    {
        await using var select = db.CreateCommand("SELECT order_id, product, quantity, ordered_at FROM reservations WHERE ordered_at >= $1 AND ordered_at < $2").With(from.ToUniversalTime(), to.ToUniversalTime());
        await using var row = await select.ExecuteReaderAsync(ct);
        var lines = new List<Reservation>();
        while (await row.ReadAsync(ct)) lines.Add(new(row.GetGuid(0), row.GetString(1), row.GetInt32(2), row.GetFieldValue<DateTimeOffset>(3)));
        return lines;
    }
}

public sealed class PositionMovedException(int partition) : Exception($"Somebody else has moved the position of partition {partition}.");

internal static class Commands
{
    public static NpgsqlCommand With(this NpgsqlCommand command, params object[] values)
    {
        foreach (var value in values) command.Parameters.Add(new() { Value = value });
        return command;
    }
}
