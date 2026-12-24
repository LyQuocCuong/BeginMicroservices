using Npgsql;

namespace ShopFlow.Catalog;

public sealed record Product(string Sku, string Name, decimal Price);

public sealed class ProductStore(NpgsqlDataSource db)
{
    public const string Schema = """
        CREATE TABLE IF NOT EXISTS products (sku text PRIMARY KEY, name text NOT NULL, price numeric(18,0) NOT NULL);
        INSERT INTO products VALUES
            ('PHONE', 'ShopFlow Phone', 20000000), ('CASE', 'Phone case', 250000), ('CHARGER', 'Charger 65W', 690000)
        ON CONFLICT DO NOTHING;
        """;

    public async Task<IReadOnlyList<Product>> ListAsync(CancellationToken ct)
    {
        await using var command = db.CreateCommand("SELECT sku, name, price FROM products ORDER BY sku");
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
}
