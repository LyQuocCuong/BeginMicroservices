extern alias ordering;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using ordering::ShopFlow.Ordering;
using ShopFlow.ServiceDefaults.Telemetry;
using ShopFlow.Tests;

namespace ShopFlow.Component.Tests;

/// <summary>What counts for the promise "confirmed or refused within 2 minutes", in a real PostgreSQL (Lab 21).</summary>
public sealed class ConfirmationJudgeTests(Stores stores) : IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateTimeOffset Start = new(2026, 12, 27, 9, 0, 0, TimeSpan.Zero);
    private readonly Measurements _measured = new();
    private readonly Clock _clock = new() { Now = Start };
    private readonly ServiceProvider _services = new ServiceCollection().AddMetrics().AddSingleton<SliCounter>().BuildServiceProvider();
    private NpgsqlDataSource _db = null!;

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }
        public override DateTimeOffset GetUtcNow() => Now;
    }

    public async ValueTask InitializeAsync() => _db = NpgsqlDataSource.Create(await stores.NewDatabaseAsync(Ct));

    public async ValueTask DisposeAsync()
    {
        await _db.DisposeAsync();
        await _services.DisposeAsync();
        _measured.Dispose();
    }

    [Fact]
    public async Task An_order_that_is_stuck_counts_as_bad_although_nothing_ever_happens_to_it()
    {
        await RunAsync(OrderStore.Schema);
        await PlacedAsync(Guid.NewGuid());

        _clock.Now = Start.AddSeconds(119);
        await JudgeAsync();
        Counted().ShouldBe((0, 0), "it still has a second");

        _clock.Now = Start.AddSeconds(121);
        await JudgeAsync();
        await JudgeAsync();
        Counted().ShouldBe((0, 1), "and it counts once, however often we look");
    }

    [Fact]
    public async Task A_cancelled_order_is_a_good_answer_and_a_late_one_is_not()
    {
        await RunAsync(OrderStore.Schema);
        var (confirmed, cancelled, late) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        foreach (var order in (Guid[])[confirmed, cancelled, late]) await PlacedAsync(order);
        await SettledAsync(confirmed, Order.Confirmed, after: 1);
        await SettledAsync(cancelled, Order.Cancelled, after: 60);
        await SettledAsync(late, Order.Confirmed, after: 300);

        // Our service was down for ten minutes: the late one was already settled when we looked for the first time.
        _clock.Now = Start.AddMinutes(10);
        await JudgeAsync();
        Counted().ShouldBe((2, 1));
    }

    [Fact]
    public async Task An_order_in_instalments_waits_for_a_person_and_is_no_broken_promise()
    {
        await RunAsync(OrderStore.Schema);
        await PlacedAsync(Guid.NewGuid(), months: 12);

        _clock.Now = Start.AddDays(2);
        await JudgeAsync();
        Counted().ShouldBe((0, 0));
    }

    [Fact]
    public async Task Two_replicas_count_every_order_once()
    {
        await RunAsync(OrderStore.Schema);
        await RunAsync($"INSERT INTO orders (id, version, customer_id, status, total, lines, placed_at, idempotency_key, request_fingerprint) "
            + $"SELECT gen_random_uuid(), 1, 'lan', 'Pending', 1, '[]', '{Start:O}', n::text, '' FROM generate_series(1, 3000) n");
        _clock.Now = Start.AddMinutes(3);

        await Task.WhenAll(Enumerable.Range(0, 2).Select(async _ => { while (await JudgeAsync() > 0) { } }));

        Counted().ShouldBe((0, 3000));
    }

    /// <summary>The first start of this version on a database that has sold for a year. Those orders must not become a thousand late ones.</summary>
    [Fact]
    public async Task Orders_from_before_the_upgrade_are_not_judged_and_new_ones_are()
    {
        await RunAsync("""
            CREATE TABLE orders (
                id uuid PRIMARY KEY, version int NOT NULL, customer_id text NOT NULL, status text NOT NULL, total numeric(18,0) NOT NULL, lines jsonb NOT NULL,
                placed_at timestamptz NOT NULL, idempotency_key text NOT NULL, request_fingerprint bytea NOT NULL, installment_months int NOT NULL DEFAULT 0,
                UNIQUE (customer_id, idempotency_key))
            """);
        await PlacedAsync(Guid.NewGuid());
        await RunAsync(OrderStore.Schema);
        await PlacedAsync(Guid.NewGuid());
        await RunAsync(OrderStore.Schema);   // every start runs it again

        _clock.Now = Start.AddMinutes(3);
        await JudgeAsync();
        Counted().ShouldBe((0, 1));
    }

    private Task<int> JudgeAsync() =>
        new ConfirmationJudge(_db, _services.GetRequiredService<SliCounter>(), _clock, NullLogger<ConfirmationJudge>.Instance).JudgeAsync(Ct);

    private (long Good, long Bad) Counted() => (Counted("good"), Counted("bad"));
    private long Counted(string result) => _measured.Of(_services, SliCounter.MetricName, ("slo", ConfirmationJudge.Slo), ("result", result)).Sum();

    private Task PlacedAsync(Guid id, int months = 0) => RunAsync(
        $"INSERT INTO orders (id, version, customer_id, status, total, lines, placed_at, idempotency_key, request_fingerprint, installment_months) "
        + $"VALUES ('{id}', 1, 'lan', 'Pending', 1, '[]', '{Start:O}', '{id}', '', {months})");

    private async Task SettledAsync(Guid id, string status, int after)
    {
        await using var connection = await _db.OpenConnectionAsync(Ct);
        await using var tx = await connection.BeginTransactionAsync(Ct);
        (await OrderStore.SettleAsync(tx, id, status, Start.AddSeconds(after), Ct)).ShouldBe(2);
        await tx.CommitAsync(Ct);
    }

    private async Task RunAsync(string sql)
    {
        await using var command = _db.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }
}
