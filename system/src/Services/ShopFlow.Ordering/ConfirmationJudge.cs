using Npgsql;
using ShopFlow.ServiceDefaults.Telemetry;

namespace ShopFlow.Ordering;

/// <summary>
/// The promise "confirmed or refused within 2 minutes" has no request that ends, so nobody is there to measure it. Measuring when the
/// answer comes looks right, and is wrong: an order that is stuck for ever would never be counted. So the judge decides at the deadline
/// at the latest, answer or not (Lab 21).
/// </summary>
public sealed class ConfirmationJudge(NpgsqlDataSource db, SliCounter sli, TimeProvider clock, ILogger<ConfirmationJudge> log) : BackgroundService
{
    public const string Slo = "confirmation";
    public static readonly TimeSpan Deadline = TimeSpan.FromMinutes(2);
    private const int Batch = 1000;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var judged = 0;
            try { judged = await JudgeAsync(stoppingToken); }
            catch (Exception ex) when (ex is NpgsqlException or TimeoutException) { log.LogWarning("The orders cannot be judged now: {Reason}", ex.Message); }
            if (judged < Batch) await Task.Delay(TimeSpan.FromSeconds(5), clock, stoppingToken);
        }
    }

    /// <summary>
    /// Counts every order that is decided: it has its answer, or its time is up. "judged" is set in the same statement, so each order
    /// counts once, whatever the number of replicas. Orders in instalments wait for a person, up to three days: another promise.
    /// </summary>
    public async Task<int> JudgeAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        await using var judge = db.CreateCommand("""
            UPDATE orders SET judged = true
            WHERE id IN (SELECT id FROM orders WHERE NOT judged AND installment_months = 0 AND (settled_at IS NOT NULL OR placed_at <= $1)
                         LIMIT $3 FOR UPDATE SKIP LOCKED)
            RETURNING coalesce(settled_at - placed_at <= $2, false)
            """);
        judge.Parameters.AddWithValue(now - Deadline);
        judge.Parameters.AddWithValue(Deadline);
        judge.Parameters.AddWithValue(Batch);

        var (good, bad) = (0, 0);
        await using (var results = await judge.ExecuteReaderAsync(ct))
            while (await results.ReadAsync(ct)) _ = results.GetBoolean(0) ? good++ : bad++;
        if (good > 0) sli.Count(Slo, good: true, good);
        if (bad > 0) sli.Count(Slo, good: false, bad);
        return good + bad;
    }
}
