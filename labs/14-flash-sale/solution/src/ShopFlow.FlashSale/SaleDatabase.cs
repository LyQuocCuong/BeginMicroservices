using Npgsql;

namespace ShopFlow.FlashSale;

/// <summary>The tables of the sale. PostgreSQL has the last word: whoever is in "purchase" gets a phone.</summary>
public sealed class SaleDatabase(NpgsqlDataSource source, SaleSettings settings)
{
    public string Item => settings.Item;

    public ValueTask<NpgsqlConnection> OpenAsync(CancellationToken ct) => source.OpenConnectionAsync(ct);

    /// <summary>One statement, one connection from the pool, one commit.</summary>
    public async Task<T?> ScalarAsync<T>(string sql, CancellationToken ct, params object[] values)
    {
        await using var connection = await OpenAsync(ct);
        return await connection.ScalarAsync<T>(sql, ct, values);
    }

    /// <summary>Stock as the row says it, purchases as counted. In a correct shop the two always add up to the total.</summary>
    public async Task<(int Total, int Stock, int Purchases, long Fence)> CountAsync(CancellationToken ct)
    {
        await using var connection = await OpenAsync(ct);
        await using var command = connection.Command("""
            SELECT total, stock, (SELECT count(*)::int FROM purchase p WHERE p.item_id = i.item_id), fence FROM sale_item i WHERE item_id = $1
            """, Item);
        await using var reader = await command.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? (reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2), reader.GetInt64(3)) : default;
    }

    public async Task<long[]> BuyersAsync(CancellationToken ct) =>
        await ScalarAsync<long[]>("SELECT coalesce(array_agg(customer_id), '{}') FROM purchase WHERE item_id = $1", ct, Item) ?? [];

    /// <summary>A page of the shop that has nothing to do with the sale, except that it uses the same database and the same pool.</summary>
    public Task<string?> ProductNameAsync(int id, CancellationToken ct) => ScalarAsync<string>("SELECT name FROM product WHERE id = $1", ct, id);

    public async Task CreateAsync(CancellationToken ct = default)
    {
        await using var connection = await OpenAsync(ct);
        await connection.ExecuteAsync("""
            SELECT pg_advisory_xact_lock(14);
            CREATE TABLE IF NOT EXISTS sale_item (
                item_id text PRIMARY KEY, total int NOT NULL, stock int NOT NULL, version bigint NOT NULL DEFAULT 0, fence bigint NOT NULL DEFAULT 0);
            CREATE TABLE IF NOT EXISTS purchase (
                item_id text NOT NULL, customer_id bigint NOT NULL, bought_at timestamptz NOT NULL DEFAULT now(), PRIMARY KEY (item_id, customer_id));
            CREATE TABLE IF NOT EXISTS product (id int PRIMARY KEY, name text NOT NULL);
            INSERT INTO product SELECT n, 'Product ' || n FROM generate_series(1, 1000) n ON CONFLICT DO NOTHING;
            """, ct);
    }

    public async Task OpenSaleAsync(int total, CancellationToken ct)
    {
        await using var connection = await OpenAsync(ct);
        await connection.ExecuteAsync("DELETE FROM purchase WHERE item_id = $1", ct, Item);
        await connection.ExecuteAsync("""
            INSERT INTO sale_item (item_id, total, stock) VALUES ($1, $2, $2)
            ON CONFLICT (item_id) DO UPDATE SET total = excluded.total, stock = excluded.total, version = 0, fence = 0
            """, ct, Item, total);
    }
}

public static class NpgsqlShortcuts
{
    /// <summary>A command with positional parameters $1, $2, ... It joins the transaction that is open on the connection.</summary>
    public static NpgsqlCommand Command(this NpgsqlConnection connection, string sql, params object[] values)
    {
        var command = new NpgsqlCommand(sql, connection);
        foreach (var value in values) command.Parameters.Add(new NpgsqlParameter { Value = value });
        return command;
    }

    public static async Task<int> ExecuteAsync(this NpgsqlConnection connection, string sql, CancellationToken ct, params object[] values)
    {
        await using var command = connection.Command(sql, values);
        return await command.ExecuteNonQueryAsync(ct);
    }

    public static async Task<T?> ScalarAsync<T>(this NpgsqlConnection connection, string sql, CancellationToken ct, params object[] values)
    {
        await using var command = connection.Command(sql, values);
        return await command.ExecuteScalarAsync(ct) is T value ? value : default;
    }
}
