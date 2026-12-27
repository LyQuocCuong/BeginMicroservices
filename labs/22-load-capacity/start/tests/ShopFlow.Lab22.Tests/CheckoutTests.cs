using System.Collections.Concurrent;
using System.Diagnostics;
using Npgsql;
using ShopFlow.Shop;
using Testcontainers.PostgreSql;

namespace ShopFlow.Lab22.Tests;

public sealed class CheckoutTests(CheckoutTests.Postgres postgres) : IClassFixture<CheckoutTests.Postgres>, IAsyncLifetime
{
    public sealed class Postgres : IAsyncLifetime
    {
        private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17-alpine").Build();
        public NpgsqlDataSource Db { get; private set; } = null!;

        public async ValueTask InitializeAsync()
        {
            await _container.StartAsync();
            Db = NpgsqlDataSource.Create(_container.GetConnectionString() + ";Maximum Pool Size=50");
            await Database.CreateAsync(Db);
        }

        public async ValueTask DisposeAsync() { await Db.DisposeAsync(); await _container.DisposeAsync(); }
    }

    /// <summary>A bank that asks the test what to do.</summary>
    private sealed class Bank(Func<int, Task<bool>> answer) : IPayments
    {
        private int _calls;
        public ConcurrentBag<Guid> Asked { get; } = [];
        public Task<bool> ChargeAsync(Guid orderId, decimal amount, CancellationToken ct) { Asked.Add(orderId); return answer(Interlocked.Increment(ref _calls)); }
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly InvoiceCounterMeter _meter = new();
    private Checkout With(IPayments bank) => new(postgres.Db, bank, _meter);

    private async Task<List<T>> QueryAsync<T>(string sql)
    {
        await using var command = postgres.Db.CreateCommand(sql);
        await using var row = await command.ExecuteReaderAsync(Ct);
        var all = new List<T>();
        while (await row.ReadAsync(Ct)) all.Add(row.GetFieldValue<T>(0));
        return all;
    }

    public async ValueTask InitializeAsync()
    {
        await QueryAsync<int>("TRUNCATE orders");
        await QueryAsync<int>("UPDATE invoice_counter SET last = 0");
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Twenty_customers_pay_at_the_same_time_and_nobody_waits_for_the_others()
    {
        var checkout = With(new Bank(async _ => { await Task.Delay(300, Ct); return true; }));
        await checkout.RunAsync(new(1), Ct);

        var clock = Stopwatch.StartNew();
        await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => checkout.RunAsync(new(1), Ct)));

        clock.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(2));               // one after the other: 6 seconds
    }

    [Fact]
    public async Task While_the_bank_thinks_we_hold_no_transaction()
    {
        List<string> open = [];
        var checkout = With(new Bank(async _ => { open = await QueryAsync<string>("SELECT state FROM pg_stat_activity WHERE state LIKE 'idle in transaction%'"); return true; }));

        await checkout.RunAsync(new(1), Ct);

        open.ShouldBeEmpty();
    }

    [Fact]
    public async Task Invoice_numbers_have_no_gaps_although_the_bank_refuses_some()
    {
        var checkout = With(new Bank(call => Task.FromResult(call % 3 != 0)));

        await Task.WhenAll(Enumerable.Range(0, 30).Select(_ => checkout.RunAsync(new(1), Ct)));

        (await QueryAsync<long>("SELECT invoice_no FROM orders WHERE invoice_no IS NOT NULL ORDER BY invoice_no")).ShouldBe(Enumerable.Range(1, 20).Select(n => (long)n));
    }

    [Fact]
    public async Task A_refused_customer_gets_no_invoice()
    {
        var result = await With(new Bank(_ => Task.FromResult(false))).RunAsync(new(1), Ct);

        result.ShouldSatisfyAllConditions(r => r.Paid.ShouldBeFalse(), r => r.InvoiceNo.ShouldBeNull());
        (await QueryAsync<string>("SELECT status FROM orders WHERE status = 'paid'")).ShouldBeEmpty();
    }

    [Fact]
    public async Task When_we_crash_at_the_bank_the_order_is_still_there_to_ask_about()
    {
        var bank = new Bank(_ => throw new HttpRequestException("The line is dead. Has the customer paid?"));

        await Should.ThrowAsync<HttpRequestException>(() => With(bank).RunAsync(new(1), Ct));

        (await QueryAsync<Guid>("SELECT id FROM orders WHERE status = 'pending'")).ShouldBe([bank.Asked.Single()]);
    }

    [Fact]
    public async Task The_meter_shows_how_long_the_shared_row_was_held()
    {
        var checkout = With(new Bank(async _ => { await Task.Delay(300, Ct); return true; }));

        for (var i = 0; i < 3; i++) await checkout.RunAsync(new(1), Ct);

        _meter.Times.ShouldBe(3);
        (_meter.Seconds / _meter.Times).ShouldBeLessThan(0.1);                  // the bank is not in it any more
    }
}
