using Npgsql;
using ShopFlow.Messaging;

namespace ShopFlow.Services;

public sealed record Price(string Sku, decimal Amount, long Version);
public sealed record PriceSnapshot(DateTimeOffset AsOf, IReadOnlyList<Price> Prices);

/// <summary>Owns the prices. Every change is stored and announced in one transaction.</summary>
public sealed class Catalog(NpgsqlDataSource db, Outbox outbox, TimeProvider clock)
{
    public const string Tables = """
        CREATE TABLE IF NOT EXISTS prices (sku text PRIMARY KEY, amount numeric NOT NULL, version bigint NOT NULL);
        INSERT INTO prices SELECT 'SKU-' || lpad(n::text, 3, '0'), 10 + n % 50, 1 FROM generate_series(1, 200) n ON CONFLICT DO NOTHING;
        """;

    public async Task<PriceSnapshot> SnapshotAsync()
    {
        var asOf = clock.GetUtcNow();   // before the read: never promise more than we saw
        return new PriceSnapshot(asOf, await ReadAsync("SELECT sku, amount, version FROM prices ORDER BY sku"));
    }

    public async Task<Price?> FindAsync(string sku) =>
        (await ReadAsync("SELECT sku, amount, version FROM prices WHERE sku = $1", sku)).SingleOrDefault();

    public async Task<Price?> ChangeAsync(string sku, decimal amount)
    {
        Price? changed = null;
        await outbox.CommitAsync(async (tx, bus) =>
        {
            await using var update = tx.Command("UPDATE prices SET amount = $2, version = version + 1 WHERE sku = $1 RETURNING version", sku, amount);
            if (await update.ExecuteScalarAsync() is not long version) return;
            changed = new Price(sku, amount, version);
            await bus.PublishAsync(new PriceChanged(sku, amount, version, clock.GetUtcNow()));
        });
        return changed;
    }

    private async Task<List<Price>> ReadAsync(string sql, params object[] values)
    {
        await using var select = db.CreateCommand(sql);
        foreach (var value in values) select.Parameters.Add(new() { Value = value });
        await using var row = await select.ExecuteReaderAsync();
        var prices = new List<Price>();
        while (await row.ReadAsync()) prices.Add(new Price(row.GetString(0), row.GetDecimal(1), row.GetInt64(2)));
        return prices;
    }
}

/// <summary>Without it a subscriber cannot tell "no price changed" from "the feed is broken": both are silence.</summary>
public sealed class PriceHeartbeat(Outbox outbox, TimeProvider clock, IConfiguration configuration) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(configuration.GetValue("Lab:HeartbeatSeconds", 30)));
        while (await timer.WaitForNextTickAsync(ct))
            await outbox.CommitAsync(async (_, bus) => await bus.PublishAsync(new PriceFeedHeartbeat(clock.GetUtcNow())), ct);
    }
}
