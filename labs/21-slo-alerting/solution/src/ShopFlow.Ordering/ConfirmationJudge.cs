using Npgsql;

namespace ShopFlow.Ordering;

/// <summary>
/// The promise "confirmed or refused within 2 minutes" has no request that ends, so nobody is there to measure it.
/// Measuring when the answer comes looks right, and is wrong: an order that is stuck forever never comes, and would never be counted.
/// So the judge decides at the deadline at the latest, answer or not.
/// </summary>
public sealed class ConfirmationJudge(NpgsqlDataSource database, SliCounter sli, TimeProvider clock)
{
    public static readonly TimeSpan Deadline = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Counts every order that is decided: it has its answer, or its time is up. "judged" is set in the same statement,
    /// so each order counts once, no matter how many instances run or how often one of them restarts.
    /// </summary>
    public async Task<(int Good, int Bad)> JudgeAsync(CancellationToken ct)
    {
        await using var judge = database.CreateCommand("""
            update orders set judged = true
            where id in (select id from orders where not judged and (answered_at is not null or placed_at <= $1) limit 1000 for update skip locked)
            returning coalesce(answered_at - placed_at <= $2, false)
            """);
        judge.Parameters.Add(new() { Value = clock.GetUtcNow() - Deadline });
        judge.Parameters.Add(new() { Value = Deadline });

        var (good, bad) = (0, 0);
        await using var results = await judge.ExecuteReaderAsync(ct);
        while (await results.ReadAsync(ct)) _ = results.GetBoolean(0) ? good++ : bad++;
        if (good > 0) sli.Count("confirmation", good: true, good);
        if (bad > 0) sli.Count("confirmation", good: false, bad);
        return (good, bad);
    }
}
