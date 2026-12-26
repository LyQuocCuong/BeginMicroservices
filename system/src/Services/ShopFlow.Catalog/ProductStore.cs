using System.ComponentModel;
using Npgsql;
using NpgsqlTypes;

namespace ShopFlow.Catalog;

// sealed + ImmutableObject: the cache may hand the same instance to every request instead of a copy.
[ImmutableObject(true)]
public sealed record Product(string Sku, string Name, decimal Price);

[ImmutableObject(true)]
public sealed record ProductList(IReadOnlyList<Product> Items);

public sealed class ProductStore(NpgsqlDataSource db)
{
    public const string Schema = """
        CREATE TABLE IF NOT EXISTS products (sku text PRIMARY KEY, name text NOT NULL, price numeric(18,0) NOT NULL);
        INSERT INTO products VALUES
            ('PHONE', 'ShopFlow Phone', 20000000), ('CASE', 'Phone case', 250000), ('CHARGER', 'Charger 65W', 690000)
        ON CONFLICT DO NOTHING;
        """;

    /// <summary>The products with these SKUs; null = all of them.</summary>
    public async Task<IReadOnlyList<Product>> ListAsync(string[]? skus, CancellationToken ct)
    {
        await using var command = db.CreateCommand("SELECT sku, name, price FROM products WHERE $1::text[] IS NULL OR sku = ANY($1) ORDER BY sku");
        command.Parameters.Add(new() { Value = (object?)skus ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text });
        await using var reader = await command.ExecuteReaderAsync(ct);
        var products = new List<Product>();
        while (await reader.ReadAsync(ct)) products.Add(new Product(reader.GetString(0), reader.GetString(1), reader.GetDecimal(2)));
        return products;
    }

    public async Task<Product?> FindAsync(string sku, CancellationToken ct)
    {
        await using var command = db.CreateCommand("SELECT sku, name, price FROM products WHERE sku = $1");
        command.Parameters.AddWithValue(sku);
        await using var reader = await command.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? new Product(reader.GetString(0), reader.GetString(1), reader.GetDecimal(2)) : null;
    }

    public async Task<bool> SetPriceAsync(string sku, decimal price, CancellationToken ct)
    {
        await using var command = db.CreateCommand("UPDATE products SET price = $2 WHERE sku = $1");
        command.Parameters.AddWithValue(sku);
        command.Parameters.AddWithValue(price);
        return await command.ExecuteNonQueryAsync(ct) == 1;
    }
}
