using ShopFlow.Subgraph;

namespace ShopFlow.Catalog;

public sealed record Product(int Id, string Name, string Category, decimal Price);

public static class Products
{
    public const int MaxPage = 50;

    public static Task<List<Product>> ByIdsAsync(IReadOnlyList<int> ids, Database db, CancellationToken ct) =>
        db.QueryAsync("SELECT id, name, category, price FROM products WHERE id = ANY($1)", Read, ct, ids.ToArray());

    public static Task<List<Product>> InCategoryAsync(string? category, int first, Database db, CancellationToken ct) =>
        db.QueryAsync("SELECT id, name, category, price FROM products WHERE $1 = '' OR category = $1 ORDER BY id LIMIT $2", Read, ct, category ?? "", first);

    private static Product Read(Npgsql.NpgsqlDataReader row) => new(row.GetInt32(0), row.GetString(1), row.GetString(2), row.GetDecimal(3));
}
