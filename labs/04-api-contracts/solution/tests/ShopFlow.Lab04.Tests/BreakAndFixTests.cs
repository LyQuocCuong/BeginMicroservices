using System.Net;

namespace ShopFlow.Lab04.Tests;

/// <summary>What "check, then write" does. These tests are green when the BUG is there.</summary>
public sealed class BreakAndFixTests(PostgresFixture postgres) : IAsyncLifetime
{
    private readonly OrderingApi _api = new(postgres, ("Idempotency:Mode", "CheckThenWrite"));

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;
    public ValueTask DisposeAsync() => _api.DisposeAsync();

    [Fact]
    public async Task One_after_the_other_looks_fine()
    {
        var phone = new Phone(_api);
        var key = Guid.NewGuid().ToString();

        using var first = await phone.OrderAsync(key);
        using var retry = await phone.OrderAsync(key);

        (await retry.OrderIdAsync()).ShouldBe(await first.OrderIdAsync());
        (await phone.OrdersInDatabaseAsync()).ShouldBe(1);
    }

    [Fact]
    public async Task At_the_same_time_both_create_an_order()
    {
        var phone = new Phone(_api);
        var key = Guid.NewGuid().ToString();
        // Both requests must be past the check before either of them may write. No timing, no luck.
        var arrived = 0;
        var bothPassedTheCheck = new TaskCompletionSource();
        _api.Faults.BeforeInsert = () =>
        {
            if (Interlocked.Increment(ref arrived) == 2) bothPassedTheCheck.SetResult();
            return bothPassedTheCheck.Task.WaitAsync(TimeSpan.FromSeconds(30));
        };

        var answers = await Task.WhenAll(phone.OrderAsync(key), phone.OrderAsync(key));

        answers.ShouldAllBe(a => a.StatusCode == HttpStatusCode.Created);
        (await answers[0].OrderIdAsync()).ShouldNotBe(await answers[1].OrderIdAsync());
        (await phone.OrdersInDatabaseAsync()).ShouldBe(2);
    }

    [Fact]
    public async Task After_a_crash_between_the_two_writes_the_retry_orders_again()
    {
        var phone = new Phone(_api);
        var key = Guid.NewGuid().ToString();
        _api.Faults.AfterInsert = () => throw new InvalidOperationException("the process died here");
        (await phone.OrderAsync(key)).StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        _api.Faults.AfterInsert = () => Task.CompletedTask;

        (await phone.OrderAsync(key)).EnsureSuccessStatusCode();

        (await phone.OrdersInDatabaseAsync()).ShouldBe(2);
    }
}
