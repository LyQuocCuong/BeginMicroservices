using Npgsql;
using NpgsqlTypes;

namespace ShopFlow.Shop;

public sealed record StockRow(string Sku, int OnHand, int Reserved, long Version)
{
    public int Available => OnHand - Reserved;
}

public sealed record ReservationRow(Guid OrderId, string Sku, int Quantity, bool Released);

public enum ReserveOutcome { Reserved, AlreadyReserved, OutOfStock, UnknownSku, Released }

/// <summary>What a write changed, so that it can be repeated in the other database.</summary>
public sealed record StockChange(StockRow Stock, ReservationRow Reservation);

/// <summary>
/// Inventory's tables in ONE database. The same class serves the old and the new one; it knows nothing about the
/// migration, except that every row can be copied safely in any order:
///   stock         carries a version  → the higher version wins
///   reservations  only ever go forward (active → released) → copying twice, or late, changes nothing
/// </summary>
public sealed class StockStore(NpgsqlDataSource db)
{
    public const string Schema = """
        CREATE SCHEMA inventory;
        CREATE TABLE inventory.stock (
            sku text COLLATE "C" PRIMARY KEY, on_hand int NOT NULL, reserved int NOT NULL DEFAULT 0, version bigint NOT NULL,
            CHECK (reserved BETWEEN 0 AND on_hand));
        CREATE TABLE inventory.reservations (
            order_id uuid NOT NULL, sku text COLLATE "C" NOT NULL, quantity int NOT NULL CHECK (quantity > 0), released boolean NOT NULL DEFAULT false,
            PRIMARY KEY (order_id, sku));
        """;

    public async Task<(ReserveOutcome Outcome, StockChange? Change)> ReserveAsync(Guid orderId, string sku, int quantity, CancellationToken ct)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);

        await using (var insert = new NpgsqlCommand(
            "INSERT INTO inventory.reservations (order_id, sku, quantity) VALUES ($1, $2, $3) ON CONFLICT DO NOTHING", connection, tx)
            { Parameters = { new() { Value = orderId }, new() { Value = sku }, new() { Value = quantity } } })
        {
            // The same order again (a retry): the stock was already taken, do not take it twice. An order whose stock was
            // given back stays dead: the customer retries with a NEW order id.
            if (await insert.ExecuteNonQueryAsync(ct) == 0)
            {
                await using var earlier = new NpgsqlCommand(
                    "SELECT released FROM inventory.reservations WHERE order_id = $1 AND sku = $2", connection, tx)
                    { Parameters = { new() { Value = orderId }, new() { Value = sku } } };
                return (await earlier.ExecuteScalarAsync(ct) is true ? ReserveOutcome.Released : ReserveOutcome.AlreadyReserved, null);
            }
        }

        var stock = await OneAsync(new NpgsqlCommand("""
            UPDATE inventory.stock SET reserved = reserved + $2, version = version + 1
            WHERE sku = $1 AND on_hand - reserved >= $2
            RETURNING sku, on_hand, reserved, version
            """, connection, tx) { Parameters = { new() { Value = sku }, new() { Value = quantity } } }, ct);
        if (stock is null)
        {
            // Ask on THIS connection. GetAsync would take a second one from the same pool while we still hold the first:
            // enough refused orders at once would wait for each other until the pool times out.
            await using var exists = new NpgsqlCommand("SELECT 1 FROM inventory.stock WHERE sku = $1", connection, tx)
                { Parameters = { new() { Value = sku } } };
            var known = await exists.ExecuteScalarAsync(ct) is not null;
            await tx.RollbackAsync(ct);   // the reservation row inserted above must go
            return (known ? ReserveOutcome.OutOfStock : ReserveOutcome.UnknownSku, null);
        }

        await tx.CommitAsync(ct);
        return (ReserveOutcome.Reserved, new StockChange(stock, new ReservationRow(orderId, sku, quantity, false)));
    }

    /// <summary>Undo of a reservation. Null when there is nothing (left) to undo.</summary>
    public async Task<StockChange?> ReleaseAsync(Guid orderId, string sku, CancellationToken ct)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);

        await using var release = new NpgsqlCommand(
            "UPDATE inventory.reservations SET released = true WHERE order_id = $1 AND sku = $2 AND NOT released RETURNING quantity", connection, tx)
            { Parameters = { new() { Value = orderId }, new() { Value = sku } } };
        if (await release.ExecuteScalarAsync(ct) is not int quantity) return null;

        var stock = await OneAsync(new NpgsqlCommand("""
            UPDATE inventory.stock SET reserved = reserved - $2, version = version + 1 WHERE sku = $1
            RETURNING sku, on_hand, reserved, version
            """, connection, tx) { Parameters = { new() { Value = sku }, new() { Value = quantity } } }, ct);
        await tx.CommitAsync(ct);
        return new StockChange(stock!, new ReservationRow(orderId, sku, quantity, true));
    }

    public async Task<StockRow?> GetAsync(string sku, CancellationToken ct) => (await GetManyAsync([sku], ct)).SingleOrDefault();

    /// <summary>One round trip for many SKUs: whoever composes data across databases needs a batch read.</summary>
    public async Task<IReadOnlyList<StockRow>> GetManyAsync(string[] skus, CancellationToken ct)
    {
        await using var command = db.CreateCommand("SELECT sku, on_hand, reserved, version FROM inventory.stock WHERE sku = ANY($1)");
        command.Parameters.Add(new() { Value = skus });
        return await ManyAsync(command, ReadStock, ct);
    }

    // ---------------------------------------------------------------- copying between databases

    public Task ApplyAsync(StockChange change, CancellationToken ct) => ApplyAsync([change.Stock], [change.Reservation], ct);

    // TODO Lab 02 (1): this upsert lets whoever comes LAST win. A backfill page read a second ago can overwrite a fresh
    // dual write. Make the higher version win (ON CONFLICT ... DO UPDATE takes a WHERE; "mine" is the existing row).
    // Look at the reservations below: which rule makes THEM safe in any order?
    /// <summary>
    /// Copies rows into this database. Dual writes and the backfill both end here, in no particular order, so a row
    /// that arrives late must never overwrite a newer one.
    /// </summary>
    public async Task ApplyAsync(IReadOnlyList<StockRow> stock, IReadOnlyList<ReservationRow> reservations, CancellationToken ct)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        await using var batch = new NpgsqlBatch(connection);
        if (stock.Count > 0)
            batch.BatchCommands.Add(new NpgsqlBatchCommand("""
                INSERT INTO inventory.stock AS mine (sku, on_hand, reserved, version)
                SELECT * FROM unnest($1, $2, $3, $4) ORDER BY 1
                ON CONFLICT (sku) DO UPDATE
                    SET on_hand = excluded.on_hand, reserved = excluded.reserved, version = excluded.version
                """)
            {
                Parameters =
                {
                    new() { Value = stock.Select(s => s.Sku).ToArray() },
                    new() { Value = stock.Select(s => s.OnHand).ToArray() },
                    new() { Value = stock.Select(s => s.Reserved).ToArray() },
                    new() { Value = stock.Select(s => s.Version).ToArray() },
                },
            });
        if (reservations.Count > 0)
            batch.BatchCommands.Add(new NpgsqlBatchCommand("""
                INSERT INTO inventory.reservations AS mine (order_id, sku, quantity, released)
                SELECT * FROM unnest($1, $2, $3, $4) ORDER BY 1, 2
                ON CONFLICT (order_id, sku) DO UPDATE SET released = true WHERE excluded.released AND NOT mine.released
                """)
            {
                Parameters =
                {
                    new() { Value = reservations.Select(r => r.OrderId).ToArray() },
                    new() { Value = reservations.Select(r => r.Sku).ToArray() },
                    new() { Value = reservations.Select(r => r.Quantity).ToArray() },
                    new() { Value = reservations.Select(r => r.Released).ToArray() },
                },
            });
        if (batch.BatchCommands.Count > 0) await batch.ExecuteNonQueryAsync(ct);
    }

    /// <summary>The next page after <paramref name="after"/> (keyset: no OFFSET, so page 400 costs the same as page 1).</summary>
    public async Task<IReadOnlyList<StockRow>> StockPageAsync(string after, int size, CancellationToken ct)
    {
        await using var command = db.CreateCommand(
            "SELECT sku, on_hand, reserved, version FROM inventory.stock WHERE sku > $1 ORDER BY sku LIMIT $2");
        command.Parameters.Add(new() { Value = after });
        command.Parameters.Add(new() { Value = size });
        return await ManyAsync(command, ReadStock, ct);
    }

    public async Task<IReadOnlyList<ReservationRow>> ReservationPageAsync(Guid afterOrder, string afterSku, int size, CancellationToken ct)
    {
        await using var command = db.CreateCommand("""
            SELECT order_id, sku, quantity, released FROM inventory.reservations
            WHERE (order_id, sku) > ($1, $2 COLLATE "C") ORDER BY order_id, sku LIMIT $3
            """);
        command.Parameters.Add(new() { Value = afterOrder });
        command.Parameters.Add(new() { Value = afterSku });
        command.Parameters.Add(new() { Value = size });
        return await ManyAsync(command, ReadReservation, ct);
    }

    public async Task<IReadOnlyList<ReservationRow>> GetReservationsAsync(Guid[] orderIds, CancellationToken ct)
    {
        await using var command = db.CreateCommand("SELECT order_id, sku, quantity, released FROM inventory.reservations WHERE order_id = ANY($1)");
        command.Parameters.Add(new() { Value = orderIds });
        return await ManyAsync(command, ReadReservation, ct);
    }

    /// <summary>Cheap enough to run while every write is waiting. Equal totals are necessary, not sufficient.</summary>
    public async Task<StockTotals> TotalsAsync(CancellationToken ct)
    {
        await using var command = db.CreateCommand("""
            SELECT (SELECT count(*) FROM inventory.stock), (SELECT coalesce(sum(version), 0)::bigint FROM inventory.stock),
                   (SELECT coalesce(sum(reserved), 0)::bigint FROM inventory.stock), r.n, r.active
            FROM (SELECT count(*) n, coalesce(sum(quantity) FILTER (WHERE NOT released), 0)::bigint active FROM inventory.reservations) r
            """);
        await using var reader = await command.ExecuteReaderAsync(ct);
        await reader.ReadAsync(ct);
        return new StockTotals(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2), reader.GetInt64(3), reader.GetInt64(4));
    }

    private static StockRow ReadStock(NpgsqlDataReader r) => new(r.GetString(0), r.GetInt32(1), r.GetInt32(2), r.GetInt64(3));
    private static ReservationRow ReadReservation(NpgsqlDataReader r) => new(r.GetGuid(0), r.GetString(1), r.GetInt32(2), r.GetBoolean(3));

    private static async Task<StockRow?> OneAsync(NpgsqlCommand command, CancellationToken ct)
    {
        await using (command) return (await ManyAsync(command, ReadStock, ct)).SingleOrDefault();
    }

    private static async Task<IReadOnlyList<T>> ManyAsync<T>(NpgsqlCommand command, Func<NpgsqlDataReader, T> read, CancellationToken ct)
    {
        var rows = new List<T>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) rows.Add(read(reader));
        return rows;
    }
}

public sealed record StockTotals(long StockRows, long VersionSum, long Reserved, long Reservations, long ActiveQuantity)
{
    /// <summary>The rule of the domain: what the stock table says is reserved is what the reservations add up to.</summary>
    public bool InvariantHolds => Reserved == ActiveQuantity;
}
