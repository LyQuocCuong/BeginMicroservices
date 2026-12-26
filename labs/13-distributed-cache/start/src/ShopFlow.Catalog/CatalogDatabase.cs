using Npgsql;

namespace ShopFlow.Catalog;

/// <summary>PostgreSQL. The product page is expensive on purpose: "bought together" reads every order that contains the product.</summary>
public sealed class CatalogDatabase(NpgsqlDataSource db, CatalogMetrics metrics)
{
    public async Task<ProductPage?> LoadProductAsync(int id, CancellationToken ct)
    {
        metrics.PageQuery();
        await using var command = db.CreateCommand("""
            SELECT p.id, p.name, p.category, p.price,
                   (SELECT coalesce(sum(l.quantity), 0)::int FROM order_lines l WHERE l.product_id = p.id),
                   ARRAY(SELECT other.product_id
                         FROM order_lines mine JOIN order_lines other ON other.order_id = mine.order_id AND other.product_id <> p.id
                         WHERE mine.product_id = p.id
                         GROUP BY other.product_id ORDER BY count(*) DESC, other.product_id LIMIT 5)
            FROM products p WHERE p.id = $1
            """);
        command.Parameters.Add(new() { Value = id });
        await using var row = await command.ExecuteReaderAsync(ct);
        return await row.ReadAsync(ct)
            ? new ProductPage(row.GetInt32(0), row.GetString(1), row.GetInt32(2), row.GetDecimal(3), row.GetInt32(4), row.GetFieldValue<int[]>(5))
            : null;
    }

    public async Task<CategoryPage?> LoadCategoryAsync(int category, int page, CancellationToken ct)
    {
        metrics.PageQuery();
        await using var command = db.CreateCommand("SELECT id, name, price FROM products WHERE category = $1 ORDER BY id LIMIT 20 OFFSET $2");
        command.Parameters.Add(new() { Value = category });
        command.Parameters.Add(new() { Value = page * 20 });
        await using var row = await command.ExecuteReaderAsync(ct);
        var items = new List<CategoryItem>();
        while (await row.ReadAsync(ct)) items.Add(new(row.GetInt32(0), row.GetString(1), row.GetDecimal(2)));
        return new CategoryPage(category, page, items);
    }

    /// <summary>The price for this customer, now. Two primary-key lookups: cheap enough to never cache.</summary>
    public async Task<decimal?> PriceForAsync(int productId, int customerId, CancellationToken ct)
    {
        await using var command = db.CreateCommand("""
            SELECT coalesce(n.price, p.price) FROM products p
            LEFT JOIN negotiated_prices n ON n.product_id = p.id AND n.customer_id = $2
            WHERE p.id = $1
            """);
        command.Parameters.Add(new() { Value = productId });
        command.Parameters.Add(new() { Value = customerId });
        return (decimal?)await command.ExecuteScalarAsync(ct);
    }

    /// <returns>The category of the product, or null when it does not exist.</returns>
    public async Task<int?> SetPriceAsync(int productId, decimal price, CancellationToken ct)
    {
        await using var command = db.CreateCommand("UPDATE products SET price = $2 WHERE id = $1 RETURNING category");
        command.Parameters.Add(new() { Value = productId });
        command.Parameters.Add(new() { Value = price });
        return (int?)await command.ExecuteScalarAsync(ct);
    }

    public async Task SetNegotiatedPriceAsync(int productId, int customerId, decimal price, CancellationToken ct)
    {
        await using var command = db.CreateCommand("""
            INSERT INTO negotiated_prices (customer_id, product_id, price) VALUES ($1, $2, $3)
            ON CONFLICT (customer_id, product_id) DO UPDATE SET price = excluded.price
            """);
        command.Parameters.Add(new() { Value = customerId });
        command.Parameters.Add(new() { Value = productId });
        command.Parameters.Add(new() { Value = price });
        await command.ExecuteNonQueryAsync(ct);
    }

    public async Task InsertOrderAsync(CheckoutRequest order, decimal unitPrice, CancellationToken ct)
    {
        await using var command = db.CreateCommand("""
            INSERT INTO placed_orders (id, product_id, customer_id, quantity, unit_price) VALUES ($1, $2, $3, $4, $5)
            ON CONFLICT (id) DO NOTHING
            """);
        command.Parameters.Add(new() { Value = order.OrderId });
        command.Parameters.Add(new() { Value = order.ProductId });
        command.Parameters.Add(new() { Value = order.CustomerId });
        command.Parameters.Add(new() { Value = order.Quantity });
        command.Parameters.Add(new() { Value = unitPrice });
        await command.ExecuteNonQueryAsync(ct);
    }

    /// <summary>Creates the tables and the demo data again. 4 products per old order, 20 categories.</summary>
    public async Task ResetAsync(int products, int oldOrders, CancellationToken ct = default)
    {
        await using var command = db.CreateCommand($"""
            DROP TABLE IF EXISTS order_lines, placed_orders, negotiated_prices, products;
            CREATE TABLE products (id int PRIMARY KEY, name text NOT NULL, category int NOT NULL, price numeric(12,0) NOT NULL);
            CREATE TABLE negotiated_prices (customer_id int, product_id int, price numeric(12,0) NOT NULL, PRIMARY KEY (customer_id, product_id));
            CREATE TABLE order_lines (order_id int NOT NULL, product_id int NOT NULL, quantity int NOT NULL);
            CREATE TABLE placed_orders (id uuid PRIMARY KEY, product_id int NOT NULL, customer_id int NOT NULL, quantity int NOT NULL, unit_price numeric(12,0) NOT NULL);
            INSERT INTO products SELECT i, 'Product ' || i, i % 20, 100000 + i * 1000 FROM generate_series(1, {products}) i;
            INSERT INTO order_lines
            SELECT o, 1 + (hashint8(o::bigint * 4 + l) & 2147483647) % {products}, 1 FROM generate_series(1, {oldOrders}) o, generate_series(0, 3) l;
            CREATE INDEX ON order_lines (product_id);
            CREATE INDEX ON order_lines (order_id);
            CREATE INDEX ON products (category);
            ANALYZE;
            """);
        command.CommandTimeout = 300;
        await command.ExecuteNonQueryAsync(ct);
    }

    public async Task<bool> IsSeededAsync(int products, CancellationToken ct = default)
    {
        await using var command = db.CreateCommand("SELECT to_regclass('products') IS NOT NULL AND to_regclass('placed_orders') IS NOT NULL");
        if (!(bool)(await command.ExecuteScalarAsync(ct))!) return false;
        await using var count = db.CreateCommand("SELECT count(*) FROM products");
        return (long)(await count.ExecuteScalarAsync(ct))! == products;
    }
}
