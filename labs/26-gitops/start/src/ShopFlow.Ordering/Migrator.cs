using System.Reflection;
using Npgsql;

namespace ShopFlow.Ordering;

/// <summary>Applies Migrations/*.sql up to the release that is being deployed. There is no way down on purpose: see the README.</summary>
public static class Migrator
{
    private static readonly Assembly Here = typeof(Migrator).Assembly;

    public static IReadOnlyList<Version> All { get; } = Here.GetManifestResourceNames().Where(n => n.EndsWith(".sql"))
        .Select(n => Version.Parse(n[..^4])).Order().ToArray();

    public static async Task<IReadOnlyList<Version>> Run(NpgsqlDataSource database, Version upTo, CancellationToken ct)
    {
        await using var connection = await database.OpenConnectionAsync(ct);
        // Two jobs at the same time: the second one waits, and then finds nothing to do.
        await Execute(connection, "SELECT pg_advisory_lock(2600)", ct);
        try { return await Apply(connection, upTo, ct); }
        // The lock belongs to the session, and the pool keeps the session open after Dispose. So give it back by hand.
        finally { await Execute(connection, "SELECT pg_advisory_unlock(2600)", CancellationToken.None); }
    }

    private static async Task<IReadOnlyList<Version>> Apply(NpgsqlConnection connection, Version upTo, CancellationToken ct)
    {
        await Execute(connection, "CREATE TABLE IF NOT EXISTS schema_migrations (version text PRIMARY KEY, applied_at timestamptz NOT NULL DEFAULT now())", ct);

        var applied = new List<Version>();
        foreach (var version in All.Where(v => v <= upTo))
        {
            await using var transaction = await connection.BeginTransactionAsync(ct);
            await using var claim = new NpgsqlCommand("INSERT INTO schema_migrations (version) VALUES ($1) ON CONFLICT DO NOTHING", connection, transaction) { Parameters = { new() { Value = version.ToString() } } };
            if (await claim.ExecuteNonQueryAsync(ct) == 0) continue;
            // ALTER TABLE waits for every running query, and every new query waits behind it. Give up instead, and let the job try again.
            await Execute(connection, "SET LOCAL lock_timeout = '3s'", ct);
            using var sql = new StreamReader(Here.GetManifestResourceStream($"{version}.sql")!);
            await Execute(connection, await sql.ReadToEndAsync(ct), ct);
            await transaction.CommitAsync(ct);
            applied.Add(version);
        }
        return applied;
    }

    private static async Task Execute(NpgsqlConnection connection, string sql, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(ct);
    }
}
