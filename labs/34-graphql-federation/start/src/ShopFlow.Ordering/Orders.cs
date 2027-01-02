using ShopFlow.Subgraph;

namespace ShopFlow.Ordering;

public sealed record Order(int Id, [property: GraphQLIgnore] int CustomerId, DateTime PlacedAt, string Status);

public sealed record OrderLine([property: GraphQLIgnore] int OrderId, int ProductId, int Quantity, decimal UnitPrice);

public static class Orders
{
    public const int MaxPage = 50;

    public static Task<List<Order>> OfCustomerAsync(int customer, int first, Database db, CancellationToken ct) => db.QueryAsync(
        "SELECT id, customer_id, placed_at, status FROM orders WHERE customer_id = $1 ORDER BY id DESC LIMIT $2", Read, ct, customer, first);

    public static Task<List<Order>> ByIdsAsync(IReadOnlyList<int> ids, Database db, CancellationToken ct) =>
        db.QueryAsync("SELECT id, customer_id, placed_at, status FROM orders WHERE id = ANY($1)", Read, ct, ids.ToArray());

    public static Task<List<OrderLine>> LinesAsync(IReadOnlyList<int> orders, Database db, CancellationToken ct) => db.QueryAsync(
        "SELECT order_id, product_id, quantity, unit_price FROM order_lines WHERE order_id = ANY($1)",
        row => new OrderLine(row.GetInt32(0), row.GetInt32(1), row.GetInt32(2), row.GetDecimal(3)), ct, orders.ToArray());

    /// <summary>What people bought together with these products, the most frequent first.</summary>
    public static Task<List<(int Product, int Other)>> BoughtTogetherAsync(IReadOnlyList<int> products, Database db, CancellationToken ct) => db.QueryAsync(
        "SELECT product_id, other_id FROM bought_together WHERE product_id = ANY($1) ORDER BY product_id, times DESC",
        row => (row.GetInt32(0), row.GetInt32(1)), ct, products.ToArray());

    private static Order Read(Npgsql.NpgsqlDataReader row) => new(row.GetInt32(0), row.GetInt32(1), row.GetDateTime(2), row.GetString(3));
}
