using System.Net;
using System.Text.Json;
using Npgsql;
using OpenFga.Sdk.Client;
using OpenFga.Sdk.Client.Model;
using OpenFga.Sdk.Exceptions;
using ShopFlow.Access;

namespace ShopFlow.Staff;

public sealed record SyncState(long Waiting, double OldestSeconds, long Refused);
public sealed record Difference(IReadOnlyList<string> Removed, IReadOnlyList<string> Added);

/// <summary>Carries the outbox of Staff to OpenFGA: in order, at least once, one worker at a time.</summary>
public sealed class RelationSync(NpgsqlDataSource database, AccessClient access, ILogger<RelationSync> log) : BackgroundService
{
    private const int Batch = 100;   // OpenFGA accepts 100 tuples in one write
    private const int Lock = 1700;
    private sealed record Change(long Id, bool Grant, Fact Fact);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var pause = TimeSpan.FromMilliseconds(200);
            try { if (await RunOnceAsync(ct) > 0) continue; }
            catch (AccessUnavailableException e) { log.LogWarning("Relations are waiting: {Reason}", e.Message); pause = TimeSpan.FromSeconds(1); }
            catch (Exception e) when (!ct.IsCancellationRequested) { log.LogError(e, "Relations are waiting"); pause = TimeSpan.FromSeconds(1); }
            await Task.Delay(pause, ct).ContinueWith(_ => { }, CancellationToken.None);
        }
    }

    /// <returns>How many changes were carried over. 0: nothing to do, or another instance is busy with it.</returns>
    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        await using var connection = await database.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        if (!await LockAsync(connection, transaction, ct)) return 0;
        var changes = await WaitingAsync(connection, transaction, ct);
        if (changes.Count == 0) return 0;

        var problems = new Dictionary<long, string>();
        try { await ApplyAsync(changes, ct); }
        catch (FgaApiError e) when (Refused(e))
        {
            // OpenFGA refuses the whole batch because of one row. That row must not hold up a revocation behind it: one by one, and put it aside.
            foreach (var change in changes)
                try { await ApplyAsync([change], ct); }
                catch (FgaApiError one) when (Refused(one)) { problems[change.Id] = one.Message; log.LogError("OpenFGA refuses {Change}: {Reason}", change, one.Message); }
        }

        await using var done = new NpgsqlCommand("update outbox set sent_at = now(), problem = p from unnest($1, $2) as done(i, p) where id = i", connection, transaction)
        {
            Parameters = { new() { Value = changes.Select(c => c.Id).ToArray() }, new() { Value = changes.Select(c => problems.GetValueOrDefault(c.Id)).ToArray() } },
        };
        await done.ExecuteNonQueryAsync(ct);
        await transaction.CommitAsync(ct);
        return changes.Count;
    }

    // Not "try again later" but "never like this": a relation that the model does not know, or the same tuple with another end.
    private static bool Refused(FgaApiError e) => e.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity or HttpStatusCode.Conflict;

    // If we stop between this and the commit above, the same rows come again. So everything in here must give the same result twice.
    private async Task ApplyAsync(IReadOnlyList<Change> changes, CancellationToken ct)
    {
        // TODO Lab 17 (4): this works once, for changes that have nothing to do with each other. Three things are missing:
        //   - the same person can be in one batch several times, but OpenFGA refuses the same tuple twice in one request. What counts?
        //   - "until 18:00" becomes "until 20:00": while the old tuple is there, the new one is a conflict (409). WriteAsync removes first.
        //   - the same batch can come twice: see Twice below.
        var remove = changes.Where(c => !c.Grant).Select(c => c.Fact).ToList();
        var add = changes.Where(c => c.Grant).Select(c => c.Fact).ToList();
        await WriteAsync(remove, add, ct);
    }

    private Task WriteAsync(IReadOnlyList<Fact> remove, IReadOnlyList<Fact> add, CancellationToken ct) => access.AskAsync(async client =>
    {
        foreach (var some in remove.Chunk(Batch)) await client.Write(new ClientWriteRequest { Deletes = [.. some.Select(Tuples.KeyOf)] }, Twice, ct);
        foreach (var some in add.Chunk(Batch)) await client.Write(new ClientWriteRequest { Writes = [.. some.Select(Tuples.From)] }, Twice, ct);
        return true;
    }, ct);

    // TODO Lab 17 (4): by default OpenFGA refuses to write what is there and to delete what is not. ConflictOptions changes that.
    private static ClientWriteOptions Twice => new();

    /// <summary>Makes OpenFGA equal to the tables of Staff. The outbox repairs nothing that did not go through it.</summary>
    public async Task<Difference> ReconcileAsync(CancellationToken ct)
    {
        await using var connection = await database.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        while (!await LockAsync(connection, transaction, ct)) await Task.Delay(50, ct);   // not while a batch is on its way

        var ours = new HashSet<Fact>();
        await using (var command = new NpgsqlCommand("""
            select 'user:' || person, job, place, until from assignments
            union all select parent, case when place like 'region:%' then 'parent' else 'region' end, place, null from places
            """, connection, transaction))
        await using (var reader = await command.ExecuteReaderAsync(ct))
            while (await reader.ReadAsync(ct)) ours.Add(FactFrom(reader, 0));
        var theirs = await access.AskAsync(client => ReadAllAsync(client, ct), ct);

        var (remove, add) = (theirs.Except(ours).ToList(), ours.Except(theirs).ToList());
        await WriteAsync(remove, add, ct);
        await using (var settled = new NpgsqlCommand("update outbox set problem = null where problem is not null", connection, transaction)) await settled.ExecuteNonQueryAsync(ct);
        await transaction.CommitAsync(ct);
        if (remove.Count + add.Count > 0) log.LogError("OpenFGA was different: removed {Removed}, added {Added}", remove.Select(Text), add.Select(Text));
        return new([.. remove.Select(Text)], [.. add.Select(Text)]);

        static string Text(Fact f) => $"{f.User} {f.Relation} {f.Object}";
    }

    private static async Task<HashSet<Fact>> ReadAllAsync(OpenFgaClient client, CancellationToken ct)
    {
        var all = new HashSet<Fact>();
        for (string? next = null; ;)
        {
            var page = await client.Read(new ClientReadRequest(), new ClientReadOptions { PageSize = 100, ContinuationToken = next }, ct);
            foreach (var key in page.Tuples.Select(t => t.Key))
                all.Add(new(key.User, key.Relation, key.Object, key.Condition is null ? null : EndOf(key.Condition.Context)));
            if (string.IsNullOrEmpty(next = page.ContinuationToken)) return all;
        }
    }

    private static DateTimeOffset EndOf(object? context) =>
        context is JsonElement json && json.TryGetProperty("end", out var end) && end.TryGetDateTimeOffset(out var time) ? time : DateTimeOffset.MinValue;

    /// <summary>What to put on a dashboard: how far OpenFGA is behind, and what it did not want.</summary>
    public async Task<SyncState> StateAsync(CancellationToken ct)
    {
        await using var command = database.CreateCommand("""
            select count(*) filter (where sent_at is null), coalesce(extract(epoch from now() - min(at) filter (where sent_at is null)), 0)::float8,
                count(*) filter (where problem is not null) from outbox
            """);
        await using var reader = await command.ExecuteReaderAsync(ct);
        await reader.ReadAsync(ct);
        return new(reader.GetInt64(0), reader.GetDouble(1), reader.GetInt64(2));
    }

    private static async Task<bool> LockAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand($"select pg_try_advisory_xact_lock({Lock})", connection, transaction);
        return (bool)(await command.ExecuteScalarAsync(ct))!;
    }

    private static async Task<List<Change>> WaitingAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand($"select id, action, subject, relation, object, until from outbox where sent_at is null order by id limit {Batch}", connection, transaction);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var changes = new List<Change>();
        while (await reader.ReadAsync(ct)) changes.Add(new(reader.GetInt64(0), reader.GetString(1) == "grant", FactFrom(reader, 2)));
        return changes;
    }

    private static Fact FactFrom(NpgsqlDataReader r, int at) => new(r.GetString(at), r.GetString(at + 1), r.GetString(at + 2), r.IsDBNull(at + 3) ? null : r.GetFieldValue<DateTimeOffset>(at + 3));
}
