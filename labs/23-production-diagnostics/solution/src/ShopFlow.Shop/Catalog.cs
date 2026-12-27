using Npgsql;

namespace ShopFlow.Shop;

public sealed record Product(int Id, string Name, decimal Price);

/// <summary>What a release adds to the product page.</summary>
public interface IPageExtra
{
    Task<string> RenderAsync(Product product, CancellationToken ct);
}

/// <summary>The release before the four others. It has been running for weeks.</summary>
public sealed class Nothing : IPageExtra
{
    public Task<string> RenderAsync(Product product, CancellationToken ct) => Task.FromResult("");
}

public sealed class Catalog(NpgsqlDataSource db)
{
    public async Task<Product?> FindAsync(int id, CancellationToken ct)
    {
        await using var command = db.CreateCommand("SELECT id, name, price FROM products WHERE id = $1");
        command.Parameters.Add(new() { Value = id });
        await using var row = await command.ExecuteReaderAsync(ct);
        return await row.ReadAsync(ct) ? new(row.GetInt32(0), row.GetString(1), row.GetDecimal(2)) : null;
    }
}

public static class Database
{
    public const int Products = 1000;

    public static async Task CreateAsync(NpgsqlDataSource db)
    {
        // A few products are not sold any more: they have a page, but no stock.
        await using var command = db.CreateCommand("""
            CREATE TABLE IF NOT EXISTS products (id int PRIMARY KEY, name text NOT NULL, price numeric(12,2) NOT NULL);
            CREATE TABLE IF NOT EXISTS stock (product_id int NOT NULL, warehouse text NOT NULL, quantity int NOT NULL, PRIMARY KEY (product_id, warehouse));
            INSERT INTO products SELECT n, 'Tea number ' || n, 5 + n % 40 FROM generate_series(1, 1000) n ON CONFLICT DO NOTHING;
            INSERT INTO stock SELECT n, w, n % 90 FROM generate_series(1, 1000) n, unnest(ARRAY['Hanoi', 'Saigon']) w WHERE n % 100 <> 0 ON CONFLICT DO NOTHING;
            """);
        await command.ExecuteNonQueryAsync();
    }
}
