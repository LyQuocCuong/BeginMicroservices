using Npgsql;

namespace ShopFlow.Payment;

public sealed record Charge(string Card, decimal Amount);

public static class Deadline
{
    /// <summary>How long the caller still waits.</summary>
    // TODO Lab 32 (5): this compares the clock of Checkout with the clock of this pod.
    public static TimeSpan Left(IHeaderDictionary headers, TimeProvider clock) =>
        DateTimeOffset.TryParse(headers["X-Deadline"], out var deadline) ? deadline - clock.GetUtcNow() : TimeSpan.FromSeconds(10);
}

public sealed class Charges(NpgsqlDataSource db)
{
    public async Task AddAsync(Guid order, Charge charge)
    {
        // Asked twice, charged once. No CancellationToken: see Lab 31.
        await using var insert = db.CreateCommand("INSERT INTO charges (order_id, card, amount) VALUES ($1, $2, $3) ON CONFLICT DO NOTHING");
        foreach (var value in new object[] { order, charge.Card, charge.Amount }) insert.Parameters.Add(new() { Value = value });
        await insert.ExecuteNonQueryAsync();
    }
}

public sealed class CreateTables(NpgsqlDataSource db, ILogger<CreateTables> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        for (; ; await Task.Delay(1000, stopping))
            try
            {
                await using var create = db.CreateCommand("BEGIN; SELECT pg_advisory_xact_lock(32); CREATE TABLE IF NOT EXISTS charges (order_id uuid PRIMARY KEY, card text NOT NULL, amount numeric NOT NULL, created_at timestamptz NOT NULL DEFAULT now()); COMMIT");
                await create.ExecuteNonQueryAsync(stopping);
                return;
            }
            catch (NpgsqlException problem) { log.LogWarning("The database is not there yet: {Problem}", problem.Message); }
    }
}
