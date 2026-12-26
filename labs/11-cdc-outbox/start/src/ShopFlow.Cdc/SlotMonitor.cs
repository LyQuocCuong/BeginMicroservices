using Npgsql;

namespace ShopFlow.Cdc;

public enum SlotHealth { Healthy, Warning, Critical }

/// <param name="RetainedBytes">WAL that PostgreSQL may not delete because of this slot. Unknown (null) once the slot is lost.</param>
/// <param name="SafeBytes">WAL that can still be written before the slot is lost. Null when there is no limit.</param>
public sealed record SlotReport(string Name, bool Active, string WalStatus, long? RetainedBytes, long? SafeBytes, TimeSpan? InactiveFor);

public sealed record SlotLimits(long RetainedBytes, TimeSpan Inactive)
{
    public static SlotLimits Default { get; } = new(RetainedBytes: 1L << 30, Inactive: TimeSpan.FromMinutes(5));
}

/// <summary>The one alert you must have before CDC goes live: a forgotten slot fills the disk of the database.</summary>
public sealed class SlotMonitor(NpgsqlDataSource db)
{
    /// <summary>Null when the slot does not exist.</summary>
    public Task<SlotReport?> ReadAsync(string slot, CancellationToken ct = default)
    {
        // TODO Lab 11 (4): read the row of this slot from pg_replication_slots.
        // Retained = pg_wal_lsn_diff(pg_current_wal_lsn(), restart_lsn); safe_wal_size and inactive_since are columns. Several can be NULL.
        throw new NotImplementedException("TODO Lab 11 (4)");
    }

    public static (SlotHealth Health, string Reason) Judge(SlotReport? slot, SlotLimits limits)
    {
        // TODO Lab 11 (4): no slot, wal_status lost or unreserved, or too much retained WAL is Critical.
        // Not read for longer than limits.Inactive is a Warning. Everything else is Healthy. Say why in Reason.
        throw new NotImplementedException("TODO Lab 11 (4)");
    }

    /// <summary>Only for a slot that is lost. Dropping a slot that still works throws away every change it was holding.</summary>
    public async Task DropLostAsync(string slot, CancellationToken ct = default)
    {
        if (await ReadAsync(slot, ct) is { WalStatus: not "lost" } alive)
            throw new InvalidOperationException($"Slot {slot} is '{alive.WalStatus}', not lost: it still holds changes nobody has read.");
        await using var command = db.CreateCommand("SELECT pg_drop_replication_slot(slot_name) FROM pg_replication_slots WHERE slot_name = $1");
        command.Parameters.AddWithValue(slot);
        await command.ExecuteNonQueryAsync(ct);
    }
}
