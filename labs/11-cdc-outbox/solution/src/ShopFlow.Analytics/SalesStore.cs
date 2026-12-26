using Npgsql;
using ShopFlow.Ordering;

namespace ShopFlow.Analytics;

/// <summary>Revenue per country, added up as events arrive. Adding is NOT repeatable, so an event that comes twice must be noticed.</summary>
public sealed class SalesStore(NpgsqlDataSource db)
{
    public async Task CreateAsync(CancellationToken ct = default)
    {
        await using var command = db.CreateCommand("""
            CREATE TABLE IF NOT EXISTS inbox (event_id uuid PRIMARY KEY, received_at timestamptz NOT NULL DEFAULT now());
            CREATE TABLE IF NOT EXISTS sales (country text PRIMARY KEY, orders bigint NOT NULL, revenue numeric(18,0) NOT NULL);
            """);
        await command.ExecuteNonQueryAsync(ct);
    }

    /// <summary>Saves a batch and returns how many events were new.</summary>
    public async Task<int> SaveAsync(IReadOnlyCollection<OrderEvent> batch, CancellationToken ct = default)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);

        // Inbox and result in ONE transaction: a crash leaves either both or nothing.
        var fresh = new HashSet<Guid>();
        await using (var insert = new NpgsqlCommand(
            "INSERT INTO inbox (event_id) SELECT DISTINCT unnest($1) ON CONFLICT DO NOTHING RETURNING event_id", connection, tx))
        {
            insert.Parameters.AddWithValue(batch.Select(e => e.EventId).ToArray());
            await using var row = await insert.ExecuteReaderAsync(ct);
            while (await row.ReadAsync(ct)) fresh.Add(row.GetGuid(0));
        }

        foreach (var country in batch.DistinctBy(e => e.EventId).Where(e => fresh.Contains(e.EventId) && e.Type == OrderEventType.OrderPlaced)
                     .GroupBy(e => e.Country).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            await using var add = new NpgsqlCommand("""
                INSERT INTO sales AS s VALUES ($1, $2, $3)
                ON CONFLICT (country) DO UPDATE SET orders = s.orders + excluded.orders, revenue = s.revenue + excluded.revenue
                """, connection, tx);
            add.Parameters.AddWithValue(country.Key);
            add.Parameters.AddWithValue((long)country.Count());
            add.Parameters.AddWithValue(country.Sum(e => e.Amount));
            await add.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
        return fresh.Count;
    }

    public async Task<(long Orders, decimal Revenue)> TotalAsync(CancellationToken ct = default)
    {
        await using var command = db.CreateCommand("SELECT coalesce(sum(orders), 0)::bigint, coalesce(sum(revenue), 0) FROM sales");
        await using var row = await command.ExecuteReaderAsync(ct);
        await row.ReadAsync(ct);
        return (row.GetInt64(0), row.GetDecimal(1));
    }
}
