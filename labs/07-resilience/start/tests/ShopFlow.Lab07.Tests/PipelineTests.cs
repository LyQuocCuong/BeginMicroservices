using System.Net;
using System.Net.Http.Headers;
using Microsoft.Extensions.Time.Testing;
using Polly;
using Polly.CircuitBreaker;
using Polly.RateLimiting;
using Polly.Timeout;
using ShopFlow.Resilience;

namespace ShopFlow.Lab07.Tests;

/// <summary>The pipeline alone, on a clock that the test moves. No network, no waiting.</summary>
public sealed class PipelineTests
{
    private readonly FakeTimeProvider _time = new();
    private int _calls;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ResiliencePipeline<HttpResponseMessage> Build(CallProtection protection)
    {
        var builder = new ResiliencePipelineBuilder<HttpResponseMessage> { TimeProvider = _time };
        CallPipeline.Configure(builder, protection);
        return builder.Build();
    }

    private Task<HttpResponseMessage> SendAsync(ResiliencePipeline<HttpResponseMessage> pipeline, Func<int, CancellationToken, Task<HttpResponseMessage>> service) =>
        pipeline.ExecuteAsync(async ct => await service(Interlocked.Increment(ref _calls), ct), Ct).AsTask();

    /// <summary>Moves the clock in small steps until the call has ended, so that the waits between retries pass by.</summary>
    private async Task RunClockUntilDoneAsync(Task call)
    {
        for (var i = 0; !call.IsCompleted && i < 100_000; i++)
        {
            _time.Advance(TimeSpan.FromMilliseconds(10));
            await Task.Yield();
        }
        call.IsCompleted.ShouldBeTrue("the call never ended");
    }

    /// <summary>The clock stands still from here on: the call must end by itself.</summary>
    private static Task EndsNowWithAsync<TException>(Task call) where TException : Exception =>
        Should.ThrowAsync<TException>(() => call.WaitAsync(TimeSpan.FromSeconds(5), Ct));

    private static async Task<HttpResponseMessage> Hang(CancellationToken ct)
    {
        await Task.Delay(Timeout.Infinite, ct);
        throw new InvalidOperationException("unreachable");
    }

    private static Task<HttpResponseMessage> Answer(HttpStatusCode status, bool retryAfter = false)
    {
        var response = new HttpResponseMessage(status);
        if (retryAfter) response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(1));
        return Task.FromResult(response);
    }

    [Fact]
    public async Task A_slow_call_is_given_up_after_the_attempt_timeout()
    {
        var call = SendAsync(Build(new() { AttemptTimeoutMs = 1000 }), (_, ct) => Hang(ct));

        _time.Advance(TimeSpan.FromMilliseconds(999));
        call.IsCompleted.ShouldBeFalse();
        _time.Advance(TimeSpan.FromMilliseconds(1));
        await EndsNowWithAsync<TimeoutRejectedException>(call);
    }

    [Fact]
    public async Task All_attempts_together_stay_inside_the_budget_and_leave_time_to_answer()
    {
        RequestBudget.Start(TimeSpan.FromMilliseconds(2500), _time);
        var call = SendAsync(Build(new() { AttemptTimeoutMs = 1000, Attempts = 5, ReserveMs = 200 }), (_, ct) => Hang(ct));

        _time.Advance(TimeSpan.FromMilliseconds(2300));   // five attempts would need more than five seconds
        await EndsNowWithAsync<TimeoutRejectedException>(call);
    }

    [Fact]
    public async Task A_short_failure_is_retried_until_it_works()
    {
        var call = SendAsync(Build(new() { AttemptTimeoutMs = 1000, Attempts = 3 }),
            (n, _) => Answer(n < 3 ? HttpStatusCode.BadGateway : HttpStatusCode.OK));

        await RunClockUntilDoneAsync(call);
        (await call).StatusCode.ShouldBe(HttpStatusCode.OK);
        _calls.ShouldBe(3);
    }

    [Theory]
    [InlineData(HttpStatusCode.PaymentRequired, false)]      // a decline stays a decline
    [InlineData(HttpStatusCode.ServiceUnavailable, true)]    // "I am full, come back later"
    public async Task Some_answers_are_never_retried(HttpStatusCode status, bool retryAfter)
    {
        // Proves that retries are on at all, so that "one call" below means something.
        var pipeline = Build(new() { AttemptTimeoutMs = 1000, Attempts = 3 });
        await RunClockUntilDoneAsync(SendAsync(pipeline, (_, _) => Answer(HttpStatusCode.BadGateway)));
        _calls.ShouldBe(3);
        _calls = 0;

        await RunClockUntilDoneAsync(SendAsync(pipeline, (_, _) => Answer(status, retryAfter)));
        _calls.ShouldBe(1);
    }

    [Fact]
    public async Task When_everything_fails_the_retry_budget_keeps_the_extra_load_small()
    {
        var pipeline = Build(new() { AttemptTimeoutMs = 1000, Attempts = 3, RetryBudget = 0.1 });

        for (var i = 0; i < 200; i++) await RunClockUntilDoneAsync(SendAsync(pipeline, (_, _) => Answer(HttpStatusCode.BadGateway)));

        // 200 first tries + 10 from the reserve + 10% of 200. Without the budget: 600.
        _calls.ShouldBeInRange(210, 231);
    }

    [Fact]
    public async Task A_full_bulkhead_refuses_at_once()
    {
        var pipeline = Build(new() { MaxConcurrent = 2 });
        var free = new TaskCompletionSource<HttpResponseMessage>();
        var inside = new[] { SendAsync(pipeline, (_, _) => free.Task), SendAsync(pipeline, (_, _) => free.Task) };

        var third = SendAsync(pipeline, (_, _) => free.Task);
        third.IsCompleted.ShouldBeTrue("no queue: a full bulkhead must not keep the caller waiting");
        await Should.ThrowAsync<RateLimiterRejectedException>(() => third);
        _calls.ShouldBe(2);

        free.SetResult(new HttpResponseMessage());
        await Task.WhenAll(inside);
        await SendAsync(pipeline, (_, _) => Answer(HttpStatusCode.OK));   // the places are free again
    }

    [Fact]
    public async Task Slow_calls_open_the_circuit_and_one_good_call_closes_it()
    {
        var pipeline = Build(new() { AttemptTimeoutMs = 100, CircuitBreaker = true, BreakSeconds = 3 });
        var slow = Enumerable.Range(0, 10).Select(_ => SendAsync(pipeline, (_, ct) => Hang(ct))).ToList();
        _time.Advance(TimeSpan.FromMilliseconds(100));
        foreach (var call in slow) await EndsNowWithAsync<TimeoutRejectedException>(call);

        await Should.ThrowAsync<BrokenCircuitException>(() => SendAsync(pipeline, (_, _) => Answer(HttpStatusCode.OK)));
        _calls.ShouldBe(10);   // Payment did not even see the eleventh

        _time.Advance(TimeSpan.FromSeconds(3.1));
        (await SendAsync(pipeline, (_, _) => Answer(HttpStatusCode.OK))).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await SendAsync(pipeline, (_, _) => Answer(HttpStatusCode.OK))).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Without_a_timeout_the_circuit_never_notices_a_slow_service()
    {
        var pipeline = Build(new() { CircuitBreaker = true });
        using var end = new CancellationTokenSource();
        var hanging = Enumerable.Range(0, 30).Select(_ => SendAsync(pipeline, (_, _) => Hang(end.Token))).ToList();
        _time.Advance(TimeSpan.FromSeconds(30));

        (await SendAsync(pipeline, (_, _) => Answer(HttpStatusCode.OK))).StatusCode.ShouldBe(HttpStatusCode.OK);
        _calls.ShouldBe(31);   // nothing has FAILED yet, so nothing is counted

        end.Cancel();
        await Should.ThrowAsync<OperationCanceledException>(() => Task.WhenAll(hanging));
    }
}
