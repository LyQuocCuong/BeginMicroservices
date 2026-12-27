using Npgsql;

namespace ShopFlow.Ordering;

/// <summary>
/// The promise "confirmed or refused within 2 minutes" has no request that ends, so nobody is there to measure it.
/// </summary>
public sealed class ConfirmationJudge(NpgsqlDataSource database, SliCounter sli)
{
    public static readonly TimeSpan Deadline = TimeSpan.FromMinutes(2);

    // TODO Lab 21 (3): this looks right, and is wrong twice.
    //  - An order that is stuck forever never gets an answer. Who counts it, and when? (parameters: "now minus Deadline", and Deadline)
    //  - Two instances read the same orders at the same time, and both count them. Decide and mark in ONE statement:
    //    update ... set judged = true where id in (select ... for update skip locked) returning ...
    public async Task<(int Good, int Bad)> JudgeAsync(CancellationToken ct)
    {
        await using var judge = database.CreateCommand("""
            select answered_at - placed_at <= $1 from orders where not judged and answered_at is not null
            """);
        judge.Parameters.Add(new() { Value = Deadline });

        var (good, bad) = (0, 0);
        await using (var results = await judge.ExecuteReaderAsync(ct))
            while (await results.ReadAsync(ct)) _ = results.GetBoolean(0) ? good++ : bad++;

        await using var mark = database.CreateCommand("update orders set judged = true where not judged and answered_at is not null");
        await mark.ExecuteNonQueryAsync(ct);
        if (good > 0) sli.Count("confirmation", good: true, good);
        if (bad > 0) sli.Count("confirmation", good: false, bad);
        return (good, bad);
    }
}
