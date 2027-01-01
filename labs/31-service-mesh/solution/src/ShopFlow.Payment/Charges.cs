using Npgsql;

namespace ShopFlow.Payment;

public sealed record Charge(string Customer, string Card, decimal Amount)
{
    /// <summary>A test card, like the ones that real payment providers have. Every charge with it fails.</summary>
    public const string BankIsDown = "4000000000000503";
}

public sealed record Summary(long Number, decimal Amount);

/// <summary>PostgreSQL without TLS. It is not HTTP, so a library for HTTP calls would not help here.</summary>
public sealed class Charges(NpgsqlDataSource db)
{
    public async Task AddAsync(Guid order, Charge charge, CancellationToken ct)
    {
        await using var insert = db.CreateCommand("INSERT INTO charges (order_id, customer, last_digits, amount) VALUES ($1, $2, $3, $4) ON CONFLICT DO NOTHING");
        foreach (var value in new object[] { order, charge.Customer, charge.Card[^4..], charge.Amount }) insert.Parameters.Add(new() { Value = value });
        await insert.ExecuteNonQueryAsync(ct);
    }

    public async Task<bool> RefundAsync(Guid order, CancellationToken ct)
    {
        await using var delete = db.CreateCommand("DELETE FROM charges WHERE order_id = $1");
        delete.Parameters.Add(new() { Value = order });
        return await delete.ExecuteNonQueryAsync(ct) > 0;
    }

    public async Task<Summary> SumAsync(CancellationToken ct)
    {
        await using var select = db.CreateCommand("SELECT count(*), coalesce(sum(amount), 0) FROM charges");
        await using var row = await select.ExecuteReaderAsync(ct);
        await row.ReadAsync(ct);
        return new(row.GetInt64(0), row.GetDecimal(1));
    }
}

public sealed class CreateTables(NpgsqlDataSource db, ILogger<CreateTables> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        for (; ; await Task.Delay(1000, stopping))
            try
            {
                await using var create = db.CreateCommand("CREATE TABLE IF NOT EXISTS charges (order_id uuid PRIMARY KEY, customer text NOT NULL, last_digits text NOT NULL, amount numeric NOT NULL)");
                await create.ExecuteNonQueryAsync(stopping);
                return;
            }
            catch (NpgsqlException problem) { log.LogWarning("The database is not there yet: {Problem}", problem.Message); }
    }
}
