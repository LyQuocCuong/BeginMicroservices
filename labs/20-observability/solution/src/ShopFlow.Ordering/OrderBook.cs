using System.Diagnostics;
using System.Text.Json;
using Npgsql;
using ShopFlow.Messaging;

namespace ShopFlow.Ordering;

public sealed record Order(string Id, string CustomerId, string Sku, int Quantity, decimal Total, string PaymentMethod, string Status, DateTimeOffset PlacedAt);

/// <summary>Orders and the messages about them, always in one transaction (outbox, Lab 08).</summary>
public sealed class OrderBook(NpgsqlDataSource database)
{
    public async Task CreateAsync()
    {
        await using var create = database.CreateCommand("""
            create table if not exists orders (id text primary key, customer_id text not null, sku text not null, quantity int not null,
                total numeric not null, payment_method text not null, status text not null, placed_at timestamptz not null);
            create table if not exists outbox (id bigserial primary key, topic text not null, key text not null, body text not null,
                trace_parent text, sent boolean not null default false);
            create index if not exists outbox_waiting on outbox (id) where not sent;
            """);
        await create.ExecuteNonQueryAsync();
    }

    public async Task AddAsync(Order o, string email, CancellationToken ct)
    {
        await using var connection = await database.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await using var batch = new NpgsqlBatch(connection, transaction)
        {
            BatchCommands =
            {
                new("insert into orders values ($1, $2, $3, $4, $5, $6, $7, $8)")
                {
                    Parameters = { P(o.Id), P(o.CustomerId), P(o.Sku), P(o.Quantity), P(o.Total), P(o.PaymentMethod), P(o.Status), P(o.PlacedAt.ToUniversalTime()) },
                },
                new("insert into outbox (topic, key, body, trace_parent) values ($1, $2, $3, $4)")
                {
                    Parameters =
                    {
                        P(Topics.Orders), P(o.Id),
                        P(JsonSerializer.Serialize(new OrderPlaced(o.Id, o.CustomerId, email, o.Total, o.PaymentMethod), JsonSerializerOptions.Web)),
                        // The relay sends the message later, when this request is long over. The trace has to wait in the table, too.
                        P((object?)Activity.Current?.Id ?? DBNull.Value),
                    },
                },
            },
        };
        await batch.ExecuteNonQueryAsync(ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>Null when the order was finished before: the same message may come twice, and is counted once.</summary>
    public async Task<Order?> FinishAsync(string id, string status, CancellationToken ct) =>
        (await ReadAsync($"update orders set status = $2 where id = $1 and status = 'Pending' returning {Columns}", [id, status], ct)).SingleOrDefault();

    public async Task<Order?> FindAsync(string id, CancellationToken ct) =>
        (await ReadAsync($"select {Columns} from orders where id = $1", [id], ct)).SingleOrDefault();

    public async Task<long> CountPendingAsync(DateTimeOffset placedUntil, CancellationToken ct)
    {
        await using var count = database.CreateCommand("select count(*) from orders where status = 'Pending' and placed_at <= $1");
        count.Parameters.Add(P(placedUntil.ToUniversalTime()));
        return (long)(await count.ExecuteScalarAsync(ct))!;
    }

    public delegate Task Send(string topic, string key, string body, string? traceParent);

    /// <summary>Sends what waits, oldest first. When sending fails, the rest stays for the next round.</summary>
    public async Task<int> SendWaitingAsync(Send send, CancellationToken ct)
    {
        await using var connection = await database.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await using var next = new NpgsqlCommand("select id, topic, key, body, trace_parent from outbox where not sent order by id limit 100 for update skip locked", connection, transaction);
        List<(long Id, string Topic, string Key, string Body, string? TraceParent)> waiting = [];
        await using (var row = await next.ExecuteReaderAsync(ct))
            while (await row.ReadAsync(ct))
                waiting.Add((row.GetInt64(0), row.GetString(1), row.GetString(2), row.GetString(3), row.IsDBNull(4) ? null : row.GetString(4)));
        if (waiting.Count == 0) return 0;

        await Task.WhenAll(waiting.Select(m => send(m.Topic, m.Key, m.Body, m.TraceParent)));
        await using var done = new NpgsqlCommand("update outbox set sent = true where id = any($1)", connection, transaction) { Parameters = { P(waiting.Select(m => m.Id).ToArray()) } };
        await done.ExecuteNonQueryAsync(ct);
        await transaction.CommitAsync(ct);
        return waiting.Count;
    }

    private const string Columns = "id, customer_id, sku, quantity, total, payment_method, status, placed_at";

    private async Task<List<Order>> ReadAsync(string sql, object[] values, CancellationToken ct)
    {
        await using var command = database.CreateCommand(sql);
        foreach (var value in values) command.Parameters.Add(P(value));
        await using var row = await command.ExecuteReaderAsync(ct);
        List<Order> orders = [];
        while (await row.ReadAsync(ct))
            orders.Add(new(row.GetString(0), row.GetString(1), row.GetString(2), row.GetInt32(3), row.GetDecimal(4), row.GetString(5), row.GetString(6), row.GetFieldValue<DateTimeOffset>(7)));
        return orders;
    }

    private static NpgsqlParameter P(object value) => new() { Value = value };
}
