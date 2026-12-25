using Npgsql;

namespace ShopFlow.Ordering.Api;

public sealed record Order(Guid Id, string CustomerId, string Sku, int Quantity, decimal TotalAmount, string Currency, OrderStatus Status, DateTimeOffset CreatedAt);

/// <summary>
/// The connection of the current request. When the idempotency middleware has opened a transaction, everything the
/// request writes joins it. Without one, every command commits on its own.
/// </summary>
public sealed class DbSession(NpgsqlDataSource db) : IAsyncDisposable
{
    private NpgsqlConnection? _connection;

    public async Task<NpgsqlConnection> OpenAsync(CancellationToken ct) => _connection ??= await db.OpenConnectionAsync(ct);

    public async Task<NpgsqlCommand> CommandAsync(string sql, CancellationToken ct, params object[] values)
    {
        var command = new NpgsqlCommand(sql, await OpenAsync(ct));
        foreach (var value in values) command.Parameters.Add(new() { Value = value });
        return command;
    }

    public ValueTask DisposeAsync() => _connection?.DisposeAsync() ?? ValueTask.CompletedTask;
}

/// <summary>Places where a test or a script can stage a race or a crash. Empty in normal operation.</summary>
public sealed class FaultPoints
{
    public Func<Task> BeforeInsert { get; set; } = () => Task.CompletedTask;
    public Func<Task> AfterInsert { get; set; } = () => Task.CompletedTask;
}

public sealed class OrderStore(DbSession session, FaultPoints faults)
{
    private const string Columns = "id, customer_id, sku, quantity, total_amount, currency, status, created_at";

    // Stands in for the price of the Catalog service.
    private static readonly Dictionary<string, decimal> Prices = new() { ["SKU-1"] = 590_000m, ["SKU-2"] = 1_250_000m, ["SKU-3"] = 89_000m };

    /// <summary>Null when the SKU does not exist.</summary>
    public async Task<Order?> PlaceAsync(string customerId, PlaceOrder request, CancellationToken ct)
    {
        if (!Prices.TryGetValue(request.Sku, out var price)) return null;

        await faults.BeforeInsert();
        await using var insert = await session.CommandAsync($"""
            INSERT INTO orders (id, customer_id, sku, quantity, total_amount, currency, status) VALUES ($1, $2, $3, $4, $5, 'VND', 'Placed')
            RETURNING {Columns}
            """, ct, Guid.CreateVersion7(), customerId, request.Sku, request.Quantity, price * request.Quantity);
        var order = (await ReadAsync(insert, ct)).Single();
        await faults.AfterInsert();
        return order;
    }

    public async Task<Order?> GetAsync(string customerId, Guid id, CancellationToken ct)
    {
        await using var command = await session.CommandAsync($"SELECT {Columns} FROM orders WHERE id = $1 AND customer_id = $2", ct, id, customerId);
        return (await ReadAsync(command, ct)).SingleOrDefault();
    }

    /// <summary>v1: page numbers. The database reads and throws away every row before the page.</summary>
    public async Task<IReadOnlyList<Order>> PageByNumberAsync(string customerId, int page, int size, CancellationToken ct)
    {
        await using var command = await session.CommandAsync(
            $"SELECT {Columns} FROM orders WHERE customer_id = $1 ORDER BY created_at DESC, id DESC LIMIT $2 OFFSET $3", ct,
            customerId, size, (long)(page - 1) * size);
        return await ReadAsync(command, ct);
    }

    /// <summary>v2: continue after the last row the client has seen. The index jumps straight to it.</summary>
    public async Task<IReadOnlyList<Order>> PageAfterAsync(string customerId, Cursor? after, int limit, CancellationToken ct)
    {
        if (after is null)
        {
            await using var firstPage = await session.CommandAsync(
                $"SELECT {Columns} FROM orders WHERE customer_id = $1 ORDER BY created_at DESC, id DESC LIMIT $2", ct, customerId, limit);
            return await ReadAsync(firstPage, ct);
        }

        // TODO Lab 04 (4): the next page: the same query, but only rows that come AFTER the cursor in this order. No OFFSET.
        //                  Several orders can have the same created_at, so compare both sort columns together (PostgreSQL can
        //                  compare rows: (a, b) < (x, y)). Npgsql wants a UTC DateTime for timestamptz: after.CreatedAt.UtcDateTime.
        throw new NotImplementedException("TODO Lab 04 (4)");
    }

    private static async Task<List<Order>> ReadAsync(NpgsqlCommand command, CancellationToken ct)
    {
        var orders = new List<Order>();
        await using var r = await command.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            orders.Add(new Order(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetInt32(3), r.GetDecimal(4), r.GetString(5),
                Enum.Parse<OrderStatus>(r.GetString(6)), r.GetFieldValue<DateTimeOffset>(7)));
        return orders;
    }
}
