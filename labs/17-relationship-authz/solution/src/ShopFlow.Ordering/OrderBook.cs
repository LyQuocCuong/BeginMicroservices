using Npgsql;
using ShopFlow.Access;

namespace ShopFlow.Ordering;

/// <param name="Warehouse">Where it leaves from.</param>
/// <param name="Dealer">Who bought it to sell it on. Most orders have none.</param>
public sealed record Order(long Id, string Warehouse, string? Dealer, decimal Total, string Status)
{
    internal string AccessId => $"order:{Id}";

    /// <summary>Ordering already has these two facts in its own database, so it tells OpenFGA instead of keeping a copy of every order there.</summary>
    internal Fact[] Facts => Dealer is null ? [new(Warehouse, "warehouse", AccessId)] : [new(Warehouse, "warehouse", AccessId), new(Dealer, "dealer", AccessId)];
}

public sealed class OrderBook(NpgsqlDataSource database)
{
    public const int Seeded = 100_000;

    // 100,000 orders in five warehouses, one in eleven bought by one of 41 dealers. Always the same ones, so that numbers can be compared.
    public async Task CreateAsync()
    {
        await using var create = database.CreateCommand($$"""
            select pg_advisory_lock(17);
            create table if not exists orders (id bigint primary key, warehouse text not null, dealer text, total numeric not null, status text not null default 'placed');
            insert into orders select n, 'warehouse:' || (array['hanoi','haiphong','danang','saigon','cantho'])[1 + n % 5],
                case when n % 11 = 0 then 'dealer:' || case n / 11 % 41 when 0 then 'thanhcong' else 'd' || n / 11 % 41 end end, 100000 + n % 900 * 1000
              from generate_series(1, {{Seeded}}) n where not exists (select from orders);
            create index if not exists orders_warehouse on orders (warehouse, id desc);
            create index if not exists orders_dealer on orders (dealer, id desc) where dealer is not null;
            select pg_advisory_unlock(17);
            """);
        await create.ExecuteNonQueryAsync();
    }

    public async Task<Order?> FindAsync(long id, CancellationToken ct)
    {
        await using var command = database.CreateCommand("select id, warehouse, dealer, total, status from orders where id = $1");
        command.Parameters.AddWithValue(id);
        return (await ReadAsync(command, ct)).SingleOrDefault();
    }

    public async Task<IReadOnlyList<Order>> PageAsync(IReadOnlyList<string> warehouses, IReadOnlyList<string> dealers, long before, int take, CancellationToken ct)
    {
        await using var command = database.CreateCommand("""
            select id, warehouse, dealer, total, status from orders
            where (warehouse = any($1) or dealer = any($2)) and id < $3 order by id desc limit $4
            """);
        command.Parameters.AddWithValue(warehouses.ToArray());
        command.Parameters.AddWithValue(dealers.ToArray());
        command.Parameters.AddWithValue(before);
        command.Parameters.AddWithValue(take);
        return await ReadAsync(command, ct);
    }

    public async Task CancelAsync(long id, CancellationToken ct)
    {
        await using var command = database.CreateCommand("update orders set status = 'cancelled' where id = $1");
        command.Parameters.AddWithValue(id);
        await command.ExecuteNonQueryAsync(ct);
    }

    private static async Task<List<Order>> ReadAsync(NpgsqlCommand command, CancellationToken ct)
    {
        var orders = new List<Order>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) orders.Add(new(reader.GetInt64(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2), reader.GetDecimal(3), reader.GetString(4)));
        return orders;
    }
}
