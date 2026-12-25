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

/// <summary>The key, the order and the stored response are ONE transaction, and the unique constraint picks the winner.</summary>
#pragma warning disable CS9113   // the parameters are unused until TODO 6 and 7 are done
public sealed class OneTransaction(DbSession session, IdempotencyOptions options) : IIdempotency
#pragma warning restore CS9113
{
    public async Task<(Verdict, StoredResponse?)> RunAsync(RequestKey request, Func<Task<StoredResponse>> handler, CancellationToken ct)
    {
        // TODO Lab 04 (6): do everything in one READ COMMITTED transaction on session.OpenAsync(ct). The handler uses the same
        //                  session, so its INSERT joins your transaction.
        //   a. Claim first, look later: INSERT the key and let the unique constraint decide (ON CONFLICT ... DO NOTHING). The
        //      number of affected rows tells you whether you are the first.
        //   b. Not the first: SELECT the row. Stored.ReadAsync turns it into Replayed or KeyReused. No row at all: StillRunning.
        //   c. The first: run the handler. If the response is not a success, return it WITHOUT commit: a key is kept if and only
        //      if its effect is kept.
        //   d. Success: store the response in the row (Stored.AddParameters gives $1..$6), commit, return Executed. The client may
        //      hang up at this point; that must not undo a finished order, so pass no cancellation token here.
        // TODO Lab 04 (7): a duplicate waits in step a until the first transaction ends. Wait options.WaitForFirst at most: set
        //                  lock_timeout for this transaction only, catch PostgresErrorCodes.LockNotAvailable, return StillRunning.
        //                  Take the limit off again before the handler runs.
        await Task.CompletedTask;
        throw new NotImplementedException("TODO Lab 04 (6)");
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
