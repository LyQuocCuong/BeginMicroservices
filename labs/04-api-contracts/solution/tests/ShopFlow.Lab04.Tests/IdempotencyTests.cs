using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using ShopFlow.Ordering.Api;

namespace ShopFlow.Lab04.Tests;

public sealed class IdempotencyTests(PostgresFixture postgres) : IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly OrderingApi _api = new(postgres, ("Idempotency:WaitForFirst", "00:00:30"));

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;
    public ValueTask DisposeAsync() => _api.DisposeAsync();

    private static string NewKey() => Guid.NewGuid().ToString();

    /// <summary>Continues when the request is inside the handler: it owns the key, its order does not exist yet.</summary>
    private static async Task IsInsideHandlerAsync(Task inside, Task<HttpResponseMessage> request)
    {
        if (await Task.WhenAny(inside, request) == request)
            Assert.Fail($"The first request never reached the handler, it got HTTP {(int)(await request).StatusCode}.");
    }

    [Fact]
    public async Task A_retry_gets_the_first_answer_again()
    {
        var phone = new Phone(_api);
        var key = NewKey();

        using var first = await phone.OrderAsync(key);
        using var retry = await phone.OrderAsync(key);

        retry.StatusCode.ShouldBe(HttpStatusCode.Created);
        retry.Headers.Location.ShouldBe(first.Headers.Location);
        (await retry.Content.ReadAsStringAsync(Ct)).ShouldBe(await first.Content.ReadAsStringAsync(Ct));
        first.Headers.Contains("Idempotent-Replayed").ShouldBeFalse();
        retry.Headers.Contains("Idempotent-Replayed").ShouldBeTrue();
        (await phone.OrdersInDatabaseAsync()).ShouldBe(1);
    }

    [Fact]
    public async Task Two_taps_at_the_same_time_create_one_order()
    {
        var phone = new Phone(_api);
        var key = NewKey();
        var insideHandler = new TaskCompletionSource();
        var goOn = new TaskCompletionSource();
        _api.Faults.BeforeInsert = async () => { insideHandler.TrySetResult(); await goOn.Task; };

        var first = phone.OrderAsync(key);
        await IsInsideHandlerAsync(insideHandler.Task, first);
        var second = phone.OrderAsync(key);
        try { await _api.SomebodyWaitsForALockAsync(Ct); }   // the second one is stopped by the unique constraint
        finally { goOn.SetResult(); }

        using var a = await first;
        using var b = await second;
        a.StatusCode.ShouldBe(HttpStatusCode.Created);
        b.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await b.OrderIdAsync()).ShouldBe(await a.OrderIdAsync());
        (await phone.OrdersInDatabaseAsync()).ShouldBe(1);
    }

    [Fact]
    public async Task Twenty_requests_at_once_create_one_order()
    {
        var phone = new Phone(_api);
        var key = NewKey();

        var answers = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => phone.OrderAsync(key)));

        answers.ShouldAllBe(a => a.StatusCode == HttpStatusCode.Created);
        answers.Count(a => !a.Headers.Contains("Idempotent-Replayed")).ShouldBe(1);
        (await phone.OrdersInDatabaseAsync()).ShouldBe(1);
    }

    [Fact]
    public async Task The_same_key_with_another_body_is_a_mistake_of_the_client()
    {
        var phone = new Phone(_api);
        var key = NewKey();
        (await phone.OrderAsync(key, quantity: 1)).EnsureSuccessStatusCode();

        using var other = await phone.OrderAsync(key, quantity: 3);

        other.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await other.ProblemTypeAsync()).ShouldBe("idempotency-key-reused");
        (await phone.OrdersInDatabaseAsync()).ShouldBe(1);
    }

    [Fact]
    public async Task A_retry_while_the_first_is_still_running_gets_409_and_can_try_again()
    {
        await using var impatient = new OrderingApi(postgres, ("Idempotency:WaitForFirst", "00:00:00.100"));
        var phone = new Phone(impatient);
        var key = NewKey();
        var insideHandler = new TaskCompletionSource();
        var goOn = new TaskCompletionSource();
        impatient.Faults.BeforeInsert = async () => { insideHandler.TrySetResult(); await goOn.Task; };
        var first = phone.OrderAsync(key);
        await IsInsideHandlerAsync(insideHandler.Task, first);

        HttpResponseMessage tooEarly;
        try { tooEarly = await phone.OrderAsync(key).WaitAsync(TimeSpan.FromSeconds(15), Ct); }
        catch { goOn.SetResult(); throw; }

        tooEarly.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await tooEarly.ProblemTypeAsync()).ShouldBe("request-in-progress");
        tooEarly.Headers.RetryAfter!.Delta.ShouldBe(TimeSpan.FromSeconds(1));

        goOn.SetResult();
        using var a = await first;
        using var later = await phone.OrderAsync(key);
        (await later.OrderIdAsync()).ShouldBe(await a.OrderIdAsync());
        (await phone.OrdersInDatabaseAsync()).ShouldBe(1);
    }

    [Fact]
    public async Task A_crash_after_the_insert_leaves_nothing_behind()
    {
        var phone = new Phone(_api);
        var key = NewKey();
        _api.Faults.AfterInsert = () => throw new InvalidOperationException("the process died here");
        (await phone.OrderAsync(key)).StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        (await phone.OrdersInDatabaseAsync()).ShouldBe(0, "the order was in the same transaction as the key");
        _api.Faults.AfterInsert = () => Task.CompletedTask;

        using var retry = await phone.OrderAsync(key);

        retry.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await phone.OrdersInDatabaseAsync()).ShouldBe(1);
    }

    [Fact]
    public async Task A_refused_order_does_not_use_up_the_key()
    {
        var phone = new Phone(_api);
        var key = NewKey();

        using var refused = await phone.OrderAsync(key, sku: "SKU-404");
        using var corrected = await phone.OrderAsync(key, sku: "SKU-2");

        refused.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await refused.ProblemTypeAsync()).ShouldBe("unknown-sku");
        corrected.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task Another_customer_with_the_same_key_gets_an_order_of_their_own()
    {
        var key = NewKey();

        using var a = await new Phone(_api).OrderAsync(key);
        using var b = await new Phone(_api).OrderAsync(key);

        (await b.OrderIdAsync()).ShouldNotBe(await a.OrderIdAsync());
    }

    [Fact]
    public async Task After_a_day_the_key_is_forgotten()
    {
        var phone = new Phone(_api);
        var key = NewKey();
        (await phone.OrderAsync(key)).EnsureSuccessStatusCode();
        await using (var age = _api.Services.GetRequiredService<NpgsqlDataSource>()
            .CreateCommand("UPDATE idempotency_keys SET created_at = created_at - interval '25 hours' WHERE customer_id = $1"))
        {
            age.Parameters.Add(new() { Value = phone.Customer });
            await age.ExecuteNonQueryAsync(Ct);
        }

        (await _api.Services.GetRequiredService<DatabaseSetup>().PurgeAsync(Ct)).ShouldBeGreaterThanOrEqualTo(1);
        (await phone.OrderAsync(key)).EnsureSuccessStatusCode();

        (await phone.OrdersInDatabaseAsync()).ShouldBe(2, "a retry that comes later than the published time is a new order");
    }

    [Fact]
    public async Task V2_insists_on_a_key_and_v1_cannot()
    {
        var phone = new Phone(_api);

        using var v2 = await phone.OrderAsync(key: null);
        using var v1 = await phone.OrderAsync(key: null, version: "v1");

        v2.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await v2.ProblemTypeAsync()).ShouldBe("idempotency-key-missing");
        v1.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Theory, InlineData("\"\""), InlineData("has space"), InlineData("a,b"), InlineData("quote\"inside")]
    public async Task A_key_that_is_not_a_key_is_refused(string key)
    {
        using var response = await new Phone(_api).OrderAsync(key);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.ProblemTypeAsync()).ShouldBe("idempotency-key-invalid");
    }

    [Fact]
    public void Quoted_and_bare_keys_are_the_same_key()
    {
        IdempotencyKey.TryParse("\"8e03978e-40d5\"", out var quoted).ShouldBeTrue();
        IdempotencyKey.TryParse("8e03978e-40d5", out var bare).ShouldBeTrue();
        quoted.ShouldBe(bare);
        IdempotencyKey.TryParse(new string('x', 256), out _).ShouldBeFalse();
    }

    [Fact]
    public void The_fingerprint_covers_method_path_and_body()
    {
        var original = IdempotencyKey.Fingerprint("POST", "/v2/orders", "{}"u8);

        IdempotencyKey.Fingerprint("POST", "/v2/orders", "{}"u8).ShouldBe(original);
        IdempotencyKey.Fingerprint("POST", "/v2/orders", "{ }"u8).ShouldNotBe(original);
        IdempotencyKey.Fingerprint("POST", "/v1/orders", "{}"u8).ShouldNotBe(original);
        IdempotencyKey.Fingerprint("PATCH", "/v2/orders", "{}"u8).ShouldNotBe(original);
    }
}
