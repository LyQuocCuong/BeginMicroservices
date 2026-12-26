using System.Globalization;
using Npgsql;
using ShopFlow.Cdc;

namespace ShopFlow.Ordering;

/// <summary>One partition per day, for example ordering.outbox_20261225. Run both methods once a day.</summary>
public sealed class OutboxPartitions(NpgsqlDataSource db)
{
    /// <summary>Creates the partitions ahead of time. An INSERT without a partition fails, and with it the order!</summary>
    public async Task CreateAsync(DateOnly first, int days, CancellationToken ct = default)
    {
        for (var day = first; day < first.AddDays(days); day = day.AddDays(1))
        {
            await using var command = db.CreateCommand(
                $"CREATE TABLE IF NOT EXISTS ordering.{Name(day)} PARTITION OF ordering.outbox FOR VALUES FROM ('{day:yyyy-MM-dd}') TO ('{day.AddDays(1):yyyy-MM-dd}')");
            await command.ExecuteNonQueryAsync(ct);
        }
    }

    public async Task<IReadOnlyList<DateOnly>> ListAsync(CancellationToken ct = default)
    {
        await using var command = db.CreateCommand(
            "SELECT c.relname FROM pg_inherits i JOIN pg_class c ON c.oid = i.inhrelid WHERE i.inhparent = 'ordering.outbox'::regclass ORDER BY 1");
        await using var reader = await command.ExecuteReaderAsync(ct);
        var days = new List<DateOnly>();
        while (await reader.ReadAsync(ct)) days.Add(DateOnly.ParseExact(reader.GetString(0)["outbox_".Length..], "yyyyMMdd", CultureInfo.InvariantCulture));
        return days;
    }

    /// <summary>
    /// Deletes whole days before <paramref name="keepFrom"/>. Does nothing while the slot is not being read: if that slot gets lost,
    /// these rows are the only copy of the events.
    /// </summary>
    public Task<IReadOnlyList<DateOnly>> DropBeforeAsync(DateOnly keepFrom, string slot, CancellationToken ct = default)
    {
        // TODO Lab 11 (7): return nothing when the slot is not Active (SlotMonitor). Otherwise, for each partition before keepFrom:
        // ALTER TABLE ordering.outbox DETACH PARTITION ... CONCURRENTLY, then DROP TABLE. Two separate commands: CONCURRENTLY
        // does not run inside a transaction. Return the days you dropped.
        throw new NotImplementedException("TODO Lab 11 (7)");
    }

    private static string Name(DateOnly day) => $"outbox_{day:yyyyMMdd}";
}
