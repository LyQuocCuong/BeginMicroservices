using Npgsql;

namespace ShopFlow.Ordering;

public sealed record PlaceOrder(string? Sku, int Quantity);

public sealed class OrderBook(NpgsqlDataSource database, TimeProvider clock)
{
    public async Task CreateTableAsync()
    {
        await using var create = database.CreateCommand("""
            create table if not exists orders (
                id uuid primary key, sku text not null, quantity int not null,
                placed_at timestamptz not null,
                answered_at timestamptz,                -- confirmed or refused: the customer knows
                judged boolean not null default false); -- counted for the SLO, once and for all
            create index if not exists orders_not_judged on orders (placed_at) where not judged;
            """);
        await create.ExecuteNonQueryAsync();
    }

    public async Task<Guid> PlaceAsync(PlaceOrder order, CancellationToken ct)
    {
        var id = Guid.CreateVersion7();
        await using var insert = database.CreateCommand("insert into orders (id, sku, quantity, placed_at) values ($1, $2, $3, $4)");
        foreach (var value in new object[] { id, order.Sku!, order.Quantity, clock.GetUtcNow() }) insert.Parameters.Add(new() { Value = value });
        await insert.ExecuteNonQueryAsync(ct);
        return id;
    }

    /// <summary>Payment and stock have answered. In this lab they always say yes to everything that waits.</summary>
    public async Task<int> AnswerWaitingAsync(CancellationToken ct)
    {
        await using var update = database.CreateCommand("update orders set answered_at = $1 where answered_at is null");
        update.Parameters.Add(new() { Value = clock.GetUtcNow() });
        return await update.ExecuteNonQueryAsync(ct);
    }
}
