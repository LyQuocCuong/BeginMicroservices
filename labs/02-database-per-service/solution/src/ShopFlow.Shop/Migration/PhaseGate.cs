using Npgsql;

namespace ShopFlow.Shop.Migration;

/// <summary>Who is written, who is read. Every step is small, deployed on its own and can be undone, until the last one.</summary>
public enum Phase
{
    /// <summary>Before: the shared database is the only one.</summary>
    OldOnly,
    /// <summary>Expand: write old, copy to new. Read old. The backfill runs here.</summary>
    DualWrite,
    /// <summary>Migrate reads: write old, copy to new. Read NEW.</summary>
    ReadNew,
    /// <summary>Migrate writes: write NEW, copy to old, so that going back is still possible.</summary>
    NewPrimary,
    /// <summary>Contract: the old tables get nothing any more. The point of no return.</summary>
    NewOnly,
}

/// <summary>
/// The current phase, and the lock that makes changing it safe while orders keep coming in.
/// A write holds the gate SHARED from reading the phase until both databases are written; a switch takes it EXCLUSIVE.
/// So no write can start under "old is the primary" and finish after "new is the primary".
/// Why an advisory lock and not SELECT ... FOR SHARE on the row: row locks let new shared lockers overtake a waiting
/// exclusive one, so under constant load the switch never gets its turn. Advisory locks queue fairly.
/// </summary>
public sealed class PhaseGate(NpgsqlDataSource db)
{
    private const long Key = 2002;

    /// <summary>For reads: a phase that is a millisecond old does no harm.</summary>
    public async Task<Phase> PeekAsync(CancellationToken ct)
    {
        await using var command = db.CreateCommand("SELECT phase FROM migration_state WHERE id = 1");
        return Enum.Parse<Phase>((string)(await command.ExecuteScalarAsync(ct))!);
    }

    public Task<Pass> EnterAsync(CancellationToken ct) => AcquireAsync("pg_advisory_xact_lock_shared", ct);

    /// <summary>Waits for the writes in flight and holds back the new ones until the pass is disposed.</summary>
    public Task<Pass> EnterExclusiveAsync(CancellationToken ct) => AcquireAsync("pg_advisory_xact_lock", ct);

    private async Task<Pass> AcquireAsync(string function, CancellationToken ct)
    {
        var connection = await db.OpenConnectionAsync(ct);
        try
        {
            var tx = await connection.BeginTransactionAsync(ct);
            // Two statements on purpose. A statement sees the data as of its START: in one combined statement the phase
            // would be the one from before the wait for the lock.
            await using var batch = new NpgsqlBatch(connection, tx)
            {
                BatchCommands = { new($"SELECT {function}({Key})"), new("SELECT phase FROM migration_state WHERE id = 1") },
            };
            await using var reader = await batch.ExecuteReaderAsync(ct);
            await reader.NextResultAsync(ct);
            await reader.ReadAsync(ct);
            return new Pass(connection, tx, Enum.Parse<Phase>(reader.GetString(0)));
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    public sealed class Pass(NpgsqlConnection connection, NpgsqlTransaction tx, Phase phase) : IAsyncDisposable
    {
        public Phase Phase { get; } = phase;

        public async Task ChangeToAsync(Phase next, CancellationToken ct)
        {
            await using var command = new NpgsqlCommand("UPDATE migration_state SET phase = $1, changed_at = now() WHERE id = 1", connection, tx)
                { Parameters = { new() { Value = next.ToString() } } };
            await command.ExecuteNonQueryAsync(ct);
            await tx.CommitAsync(ct);
        }

        public async ValueTask DisposeAsync()
        {
            await tx.DisposeAsync();          // rolls back if not committed; either way the advisory lock is released
            await connection.DisposeAsync();
        }
    }
}
