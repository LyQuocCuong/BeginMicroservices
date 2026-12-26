using System.Text.Json;
using Npgsql;

namespace ShopFlow.Ordering;

public sealed record Order(Guid Id, string CustomerId, string Sku, int Quantity, decimal Total, string Status, DateTimeOffset PlacedAt);
public sealed record OrderPlaced(Guid OrderId, string CustomerId, decimal Total);
public sealed record PaymentReceived(Guid OrderId, decimal Amount);
public sealed record RefundRequested(Guid OrderId, decimal Amount);

/// <summary>Orders and the messages about them, always in one transaction (outbox, Lab 08).</summary>
public sealed class OrderBook(NpgsqlDataSource database)
{
    public async Task CreateAsync()
    {
        await using var create = database.CreateCommand("""
            create table if not exists orders (id uuid primary key, customer_id text not null, sku text not null, quantity int not null,
                total numeric not null, status text not null, placed_at timestamptz not null);
            create table if not exists outbox (id bigserial primary key, queue text not null, body text not null, sent boolean not null default false);
            """);
        await create.ExecuteNonQueryAsync();
    }

    public Task AddAsync(Order o, CancellationToken ct) => WriteAsync(
        "insert into orders values ($1, $2, $3, $4, $5, $6, $7)", [o.Id, o.CustomerId, o.Sku, o.Quantity, o.Total, o.Status, o.PlacedAt.ToUniversalTime()],
        "order-placed", new OrderPlaced(o.Id, o.CustomerId, o.Total), ct);

    /// <summary>A second message about the same payment changes nothing. Money for a cancelled order goes back.</summary>
    public async Task PaidAsync(PaymentReceived payment, CancellationToken ct)
    {
        await using var pay = Command("update orders set status = 'Paid' where id = $1 and status = 'AwaitingPayment'", payment.OrderId);
        if (await pay.ExecuteNonQueryAsync(ct) == 1) return;
        await WriteAsync("update orders set status = 'Refunded' where id = $1 and status = 'Cancelled'", [payment.OrderId],
            "refund-requested", new RefundRequested(payment.OrderId, payment.Amount), ct);
    }

    public async Task<int> CancelUnpaidAsync(DateTimeOffset placedUntil, CancellationToken ct)
    {
        await using var cancel = Command("update orders set status = 'Cancelled' where status = 'AwaitingPayment' and placed_at <= $1", placedUntil.ToUniversalTime());
        return await cancel.ExecuteNonQueryAsync(ct);
    }

    public async Task<Order?> FindAsync(Guid id, CancellationToken ct) => (await ReadAsync("id = $1", id, ct)).SingleOrDefault();
    public Task<List<Order>> OfCustomerAsync(string customer, CancellationToken ct) => ReadAsync("customer_id = $1 order by placed_at, id", customer, ct);

    /// <summary>Sends what waits, oldest first. When sending fails, the rest stays for the next round.</summary>
    public async Task SendWaitingAsync(Func<string, string, Task> send, CancellationToken ct)
    {
        while (true)
        {
            await using var connection = await database.OpenConnectionAsync(ct);
            await using var transaction = await connection.BeginTransactionAsync(ct);
            await using var next = new NpgsqlCommand("select id, queue, body from outbox where not sent order by id limit 1 for update skip locked", connection, transaction);
            long id; string queue, body;
            await using (var row = await next.ExecuteReaderAsync(ct))
            {
                if (!await row.ReadAsync(ct)) return;
                (id, queue, body) = (row.GetInt64(0), row.GetString(1), row.GetString(2));
            }
            await send(queue, body);
            await using var done = new NpgsqlCommand("update outbox set sent = true where id = $1", connection, transaction) { Parameters = { new() { Value = id } } };
            await done.ExecuteNonQueryAsync(ct);
            await transaction.CommitAsync(ct);
        }
    }

    // The message is only written when the change really changed a row.
    private async Task WriteAsync(string change, object[] values, string queue, object message, CancellationToken ct)
    {
        await using var connection = await database.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await using var first = new NpgsqlCommand(change, connection, transaction);
        foreach (var value in values) first.Parameters.Add(new() { Value = value });
        if (await first.ExecuteNonQueryAsync(ct) == 0) return;
        await using var second = new NpgsqlCommand("insert into outbox (queue, body) values ($1, $2)", connection, transaction)
            { Parameters = { new() { Value = queue }, new() { Value = JsonSerializer.Serialize(message, JsonSerializerOptions.Web) } } };
        await second.ExecuteNonQueryAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private async Task<List<Order>> ReadAsync(string where, object value, CancellationToken ct)
    {
        await using var select = Command($"select id, customer_id, sku, quantity, total, status, placed_at from orders where {where}", value);
        await using var row = await select.ExecuteReaderAsync(ct);
        List<Order> orders = [];
        while (await row.ReadAsync(ct))
            orders.Add(new(row.GetGuid(0), row.GetString(1), row.GetString(2), row.GetInt32(3), row.GetDecimal(4), row.GetString(5), row.GetFieldValue<DateTimeOffset>(6)));
        return orders;
    }

    private NpgsqlCommand Command(string sql, object value)
    {
        var command = database.CreateCommand(sql);
        command.Parameters.Add(new() { Value = value });
        return command;
    }
}
