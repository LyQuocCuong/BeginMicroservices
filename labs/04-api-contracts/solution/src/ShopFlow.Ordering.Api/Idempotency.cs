using System.Data;
using Npgsql;
using NpgsqlTypes;

namespace ShopFlow.Ordering.Api;

public enum IdempotencyMode { OneTransaction, CheckThenWrite }

public sealed class IdempotencyOptions
{
    public IdempotencyMode Mode { get; init; } = IdempotencyMode.OneTransaction;
    /// <summary>How long a duplicate waits for the first request before it gets a 409.</summary>
    public TimeSpan WaitForFirst { get; init; } = TimeSpan.FromSeconds(2);
    /// <summary>After this time a key is forgotten and would create a new order. Publish it in the API documentation.</summary>
    public TimeSpan KeepFor { get; init; } = TimeSpan.FromDays(1);
}

public sealed record RequestKey(string CustomerId, string Key, byte[] Fingerprint);

public sealed record StoredResponse(int Status, string? ContentType, string? Location, byte[] Body)
{
    public bool IsSuccess => Status is >= 200 and < 300;
}

public enum Verdict { Executed, Replayed, KeyReused, StillRunning }

public interface IIdempotency
{
    /// <summary>Runs <paramref name="handler"/> at most once per key, or returns what the first run answered.</summary>
    Task<(Verdict Verdict, StoredResponse? Response)> RunAsync(RequestKey request, Func<Task<StoredResponse>> handler, CancellationToken ct);
}

/// <summary>
/// The key, the order and the stored response are ONE transaction, and the unique constraint picks the winner:
///   two requests at once     → the second INSERT waits for the first transaction, then sees its row
///   the first one fails      → everything rolls back, the key is free again
///   the process dies halfway → PostgreSQL closes the connection and rolls back; there is no half-finished state to repair
/// Only for work that lives in this database. A call to a payment provider inside would hold the transaction open.
/// </summary>
public sealed class OneTransaction(DbSession session, IdempotencyOptions options) : IIdempotency
{
    public async Task<(Verdict, StoredResponse?)> RunAsync(RequestKey request, Func<Task<StoredResponse>> handler, CancellationToken ct)
    {
        var connection = await session.OpenAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);

        bool first;
        try { first = await ClaimAsync(connection, request, ct); }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.LockNotAvailable) { return (Verdict.StillRunning, null); }

        if (!first)
        {
            await using var select = new NpgsqlCommand(
                "SELECT fingerprint, status, content_type, location, body FROM idempotency_keys WHERE customer_id = $1 AND key = $2", connection)
                { Parameters = { new() { Value = request.CustomerId }, new() { Value = request.Key } } };
            return await Stored.ReadAsync(select, request, ct) ?? (Verdict.StillRunning, null);   // null: it expired this very moment
        }

        var response = await handler();

        // A key is kept if and only if its effect is kept. A refused or failed request changed nothing: the customer may
        // correct it, or try again, with the same key.
        if (!response.IsSuccess) return (Verdict.Executed, response);

        // From here on the work is done. A client that hangs up now must not undo it: no cancellation token.
        await using var save = new NpgsqlCommand(
            "UPDATE idempotency_keys SET status = $3, content_type = $4, location = $5, body = $6 WHERE customer_id = $1 AND key = $2", connection);
        Stored.AddParameters(save, request, response);
        await save.ExecuteNonQueryAsync(CancellationToken.None);
        await tx.CommitAsync(CancellationToken.None);
        return (Verdict.Executed, response);
    }

    /// <summary>True when this request is the first. False when the key is taken. Throws 55P03 when the wait takes too long.</summary>
    private async Task<bool> ClaimAsync(NpgsqlConnection connection, RequestKey request, CancellationToken ct)
    {
        await using var limit = new NpgsqlCommand("SELECT set_config('lock_timeout', $1, true)", connection)
            { Parameters = { new() { Value = $"{(int)options.WaitForFirst.TotalMilliseconds}ms" } } };
        await limit.ExecuteNonQueryAsync(ct);

        await using var claim = new NpgsqlCommand("""
            INSERT INTO idempotency_keys (customer_id, key, fingerprint) VALUES ($1, $2, $3)
            ON CONFLICT (customer_id, key) DO NOTHING
            """, connection)
            { Parameters = { new() { Value = request.CustomerId }, new() { Value = request.Key }, new() { Value = request.Fingerprint } } };
        var first = await claim.ExecuteNonQueryAsync(ct) == 1;

        // The limit was for the key only, not for the locks of the business code.
        await using var noLimit = new NpgsqlCommand("SELECT set_config('lock_timeout', '0', true)", connection);
        await noLimit.ExecuteNonQueryAsync(ct);
        return first;
    }
}

/// <summary>
/// BROKEN ON PURPOSE (Break &amp; Fix): looks right, passes every test that sends one request after the other.
/// Two requests at the same time both find nothing, and both create an order. A crash between the order and the last
/// INSERT forgets the key.
/// </summary>
public sealed class CheckThenWrite(DbSession session) : IIdempotency
{
    public async Task<(Verdict, StoredResponse?)> RunAsync(RequestKey request, Func<Task<StoredResponse>> handler, CancellationToken ct)
    {
        await using (var check = await session.CommandAsync(
            "SELECT fingerprint, status, content_type, location, body FROM seen_requests WHERE customer_id = $1 AND key = $2 LIMIT 1", ct,
            request.CustomerId, request.Key))
        {
            if (await Stored.ReadAsync(check, request, ct) is { } seen) return seen;
        }

        var response = await handler();
        if (!response.IsSuccess) return (Verdict.Executed, response);

        await using var write = new NpgsqlCommand(
            "INSERT INTO seen_requests (customer_id, key, status, content_type, location, body, fingerprint) VALUES ($1, $2, $3, $4, $5, $6, $7)",
            await session.OpenAsync(ct));
        Stored.AddParameters(write, request, response);
        write.Parameters.Add(new() { Value = request.Fingerprint });
        await write.ExecuteNonQueryAsync(CancellationToken.None);
        return (Verdict.Executed, response);
    }
}

internal static class Stored
{
    public static async Task<(Verdict, StoredResponse?)?> ReadAsync(NpgsqlCommand select, RequestKey request, CancellationToken ct)
    {
        await using var r = await select.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        if (!r.GetFieldValue<byte[]>(0).AsSpan().SequenceEqual(request.Fingerprint)) return (Verdict.KeyReused, null);
        return (Verdict.Replayed, new StoredResponse(r.GetInt32(1), r.IsDBNull(2) ? null : r.GetString(2),
            r.IsDBNull(3) ? null : r.GetString(3), r.GetFieldValue<byte[]>(4)));
    }

    public static void AddParameters(NpgsqlCommand command, RequestKey request, StoredResponse response)
    {
        command.Parameters.Add(new() { Value = request.CustomerId });
        command.Parameters.Add(new() { Value = request.Key });
        command.Parameters.Add(new() { Value = response.Status });
        command.Parameters.Add(new() { Value = (object?)response.ContentType ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        command.Parameters.Add(new() { Value = (object?)response.Location ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        command.Parameters.Add(new() { Value = response.Body });
    }
}
