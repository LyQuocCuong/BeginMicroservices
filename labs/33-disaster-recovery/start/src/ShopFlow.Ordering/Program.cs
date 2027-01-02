using System.Text.Json;
using Confluent.Kafka;
using Npgsql;

// Ordering owns the truth about orders. It writes the order and the event in one transaction (Lab 11).
var builder = WebApplication.CreateBuilder(args);
builder.Services.AddProblemDetails();
builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(builder.Configuration.GetConnectionString("ordering") ?? throw new InvalidOperationException("ConnectionStrings:ordering is missing")));
builder.Services.AddHostedService<Outbox>();
var app = builder.Build();
app.UseExceptionHandler();
app.MapGet("/health", () => "ok");

app.MapPost("/orders", async (PlaceOrder order, NpgsqlDataSource db, CancellationToken ct) =>
{
    if (order.Quantity is < 1 or > 100) return Results.Problem("The quantity has to be between 1 and 100.", statusCode: StatusCodes.Status400BadRequest);
    var placed = new OrderPlaced(Guid.CreateVersion7(), order.Product, order.Quantity, order.Quantity * 10m, DateTimeOffset.UtcNow);
    await using var insert = db.CreateCommand("""
        WITH placed AS (INSERT INTO orders (id, product, quantity, amount, ordered_at) VALUES ($1, $2, $3, $4, $5))
        INSERT INTO outbox (order_id, event) VALUES ($1, $6)
        """);
    foreach (var value in new object[] { placed.Id, placed.Product, placed.Quantity, placed.Amount, placed.OrderedAt, JsonSerializer.Serialize(placed, JsonSerializerOptions.Web) }) insert.Parameters.Add(new() { Value = value });
    await insert.ExecuteNonQueryAsync(ct);
    return Results.Created($"/orders/{placed.Id}", new { placed.Id });
});

// What Ordering believes has happened. Others may compare it with what they believe, and nobody has to look into this database.
app.MapGet("/books", async (DateTimeOffset from, DateTimeOffset to, NpgsqlDataSource db, CancellationToken ct) =>
{
    await using var select = db.CreateCommand("SELECT id, product, quantity, amount, ordered_at FROM orders WHERE ordered_at >= $1 AND ordered_at < $2");
    select.Parameters.Add(new() { Value = from.ToUniversalTime() });
    select.Parameters.Add(new() { Value = to.ToUniversalTime() });
    await using var row = await select.ExecuteReaderAsync(ct);
    var lines = new List<OrderPlaced>();
    while (await row.ReadAsync(ct)) lines.Add(new(row.GetGuid(0), row.GetString(1), row.GetInt32(2), row.GetDecimal(3), row.GetFieldValue<DateTimeOffset>(4)));
    return lines;
});

app.Run();

public sealed record PlaceOrder(string Product, int Quantity);
public sealed record OrderPlaced(Guid Id, string Product, int Quantity, decimal Amount, DateTimeOffset OrderedAt);

/// <summary>Takes the events out of the database and brings them to Kafka. One pod, so the order stays the same.</summary>
public sealed class Outbox(NpgsqlDataSource db, IConfiguration config, ILogger<Outbox> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        using var producer = new ProducerBuilder<string, string>(new ProducerConfig { BootstrapServers = config["Kafka"], EnableIdempotence = true, LingerMs = 5 }).Build();
        for (var ready = false; ; await Task.Delay(100, stopping))
            try
            {
                if (!ready)
                {
                    await using var create = db.CreateCommand("""
                        CREATE TABLE IF NOT EXISTS orders (id uuid PRIMARY KEY, product text NOT NULL, quantity int NOT NULL, amount numeric NOT NULL, ordered_at timestamptz NOT NULL);
                        CREATE INDEX IF NOT EXISTS orders_time ON orders (ordered_at);
                        CREATE TABLE IF NOT EXISTS outbox (seq bigserial PRIMARY KEY, order_id uuid NOT NULL, event text NOT NULL);
                        """);
                    await create.ExecuteNonQueryAsync(stopping);
                    ready = true;
                }
                while (await SendAsync(producer, stopping) > 0) { }
            }
            catch (Exception problem) when (problem is NpgsqlException or KafkaException) { log.LogWarning("The events have to wait: {Problem}", problem.Message); }
    }

    private async Task<int> SendAsync(IProducer<string, string> producer, CancellationToken ct)
    {
        var sent = new List<(long Seq, Task Delivery)>();
        await using (var select = db.CreateCommand("SELECT seq, order_id, event FROM outbox ORDER BY seq LIMIT 500"))
        await using (var row = await select.ExecuteReaderAsync(ct))
            while (await row.ReadAsync(ct)) sent.Add((row.GetInt64(0), producer.ProduceAsync("orders", new() { Key = row.GetGuid(1).ToString(), Value = row.GetString(2) }, ct)));
        if (sent.Count == 0) return 0;
        await Task.WhenAll(sent.Select(s => s.Delivery));
        // By number, not "everything up to the last one": a slower transaction may have a lower number and appear only now.
        await using var delete = db.CreateCommand("DELETE FROM outbox WHERE seq = ANY($1)");
        delete.Parameters.Add(new() { Value = sent.Select(s => s.Seq).ToArray() });
        await delete.ExecuteNonQueryAsync(ct);
        return sent.Count;
    }
}
