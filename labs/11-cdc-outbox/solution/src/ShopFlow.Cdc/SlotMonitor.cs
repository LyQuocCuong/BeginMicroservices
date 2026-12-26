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
    public async Task<SlotReport?> ReadAsync(string slot, CancellationToken ct = default)
    {
        await using var command = db.CreateCommand("""
            SELECT active, wal_status, pg_wal_lsn_diff(pg_current_wal_lsn(), restart_lsn)::bigint, safe_wal_size, clock_timestamp() - inactive_since
            FROM pg_replication_slots WHERE slot_name = $1
            """);
        command.Parameters.AddWithValue(slot);
        await using var row = await command.ExecuteReaderAsync(ct);
        if (!await row.ReadAsync(ct)) return null;
        return new SlotReport(slot, row.GetBoolean(0), row.IsDBNull(1) ? "none" : row.GetString(1),
            row.IsDBNull(2) ? null : row.GetInt64(2), row.IsDBNull(3) ? null : row.GetInt64(3), row.IsDBNull(4) ? null : row.GetTimeSpan(4));
    }

    public static (SlotHealth Health, string Reason) Judge(SlotReport? slot, SlotLimits limits)
    {
        if (slot is null) return (SlotHealth.Critical, "the slot does not exist: nothing is being captured");
        if (slot.WalStatus == "lost") return (SlotHealth.Critical, "the slot is lost: drop it, resume the connector, let it take a snapshot");
        if (slot.WalStatus == "unreserved") return (SlotHealth.Critical, "the next checkpoint makes the slot lost");
        if (slot.RetainedBytes > limits.RetainedBytes) return (SlotHealth.Critical, $"holds back {slot.RetainedBytes >> 20} MB of WAL");
        if (!slot.Active && slot.InactiveFor > limits.Inactive) return (SlotHealth.Warning, $"nobody has read it for {slot.InactiveFor:hh\\:mm\\:ss}");
        return (SlotHealth.Healthy, slot.Active ? "read by a connector" : "not read right now");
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
