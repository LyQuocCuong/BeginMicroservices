using System.Text.Json;
using Confluent.Kafka;
using Npgsql;

// Payment charges every order once. Its database is healthy in this lab: it is the witness.
var builder = WebApplication.CreateBuilder(args);
builder.Services.AddProblemDetails();
builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(builder.Configuration.GetConnectionString("payment") ?? throw new InvalidOperationException("ConnectionStrings:payment is missing")));
builder.Services.AddHostedService<Charges>();
var app = builder.Build();
app.UseExceptionHandler();
app.MapGet("/health", () => "ok");
app.MapGet("/books", async (DateTimeOffset from, DateTimeOffset to, NpgsqlDataSource db, CancellationToken ct) =>
{
    await using var select = db.CreateCommand("SELECT order_id, amount, ordered_at FROM charges WHERE ordered_at >= $1 AND ordered_at < $2");
    select.Parameters.Add(new() { Value = from.ToUniversalTime() });
    select.Parameters.Add(new() { Value = to.ToUniversalTime() });
    await using var row = await select.ExecuteReaderAsync(ct);
    var lines = new List<Charge>();
    while (await row.ReadAsync(ct)) lines.Add(new(row.GetGuid(0), row.GetDecimal(1), row.GetFieldValue<DateTimeOffset>(2)));
    return lines;
});
app.Run();

public sealed record Charge(Guid Id, decimal Amount, DateTimeOffset OrderedAt);

public sealed class Charges(NpgsqlDataSource db, IConfiguration config, ILogger<Charges> log) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stopping) => Task.Run(async () =>
    {
        for (; !stopping.IsCancellationRequested; await Task.Delay(1000, stopping))
            try
            {
                await using (var create = db.CreateCommand("CREATE TABLE IF NOT EXISTS charges (order_id uuid PRIMARY KEY, amount numeric NOT NULL, ordered_at timestamptz NOT NULL); CREATE INDEX IF NOT EXISTS charges_time ON charges (ordered_at)"))
                    await create.ExecuteNonQueryAsync(stopping);
                using var consumer = new ConsumerBuilder<Ignore, string>(new ConsumerConfig { BootstrapServers = config["Kafka"], GroupId = "payment", EnableAutoCommit = false, AutoOffsetReset = AutoOffsetReset.Earliest }).Build();
                consumer.Subscribe("orders");
                while (!stopping.IsCancellationRequested)
                {
                    var charge = JsonSerializer.Deserialize<Charge>(consumer.Consume(stopping).Message.Value, JsonSerializerOptions.Web)!;
                    await using var insert = db.CreateCommand("INSERT INTO charges (order_id, amount, ordered_at) VALUES ($1, $2, $3) ON CONFLICT DO NOTHING");
                    foreach (var value in new object[] { charge.Id, charge.Amount, charge.OrderedAt }) insert.Parameters.Add(new() { Value = value });
                    await insert.ExecuteNonQueryAsync(stopping);
                    consumer.Commit();
                }
            }
            catch (Exception problem) when (problem is NpgsqlException or KafkaException) { log.LogWarning("Starting again: {Problem}", problem.Message); }
    }, stopping);
}
