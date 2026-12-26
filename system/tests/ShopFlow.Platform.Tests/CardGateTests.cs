using Microsoft.Extensions.Options;
using Polly;
using Polly.CircuitBreaker;
using ShopFlow.Payment;

namespace ShopFlow.Platform.Tests;

/// <summary>What Payment does when the bank is slow, broken or busy. Everything ends in an exception that Program.cs sends back to the queue.</summary>
public sealed class CardGateTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_bank_that_does_not_answer_is_given_up_on()
    {
        var gate = Gate(new Bank(async ct => { await Task.Delay(Timeout.Infinite, ct); return new(true, "never"); }), timeoutMs: 50);

        await Should.ThrowAsync<ExecutionRejectedException>(() => gate.ChargeAsync("order-1", 100, Ct));
    }

    [Fact]
    public async Task A_broken_bank_is_left_alone_after_a_few_failures()
    {
        var bank = new Bank(_ => throw new CardProviderException("system error"));
        var gate = Gate(bank);

        for (var i = 0; i < 10; i++) await Should.ThrowAsync<CardProviderException>(() => gate.ChargeAsync("order-1", 100, Ct));
        await Should.ThrowAsync<BrokenCircuitException>(() => gate.ChargeAsync("order-1", 100, Ct));

        bank.Calls.ShouldBe(10);
    }

    [Fact]
    public async Task Never_more_charges_at_once_than_the_bank_gives_us_sessions()
    {
        var open = new TaskCompletionSource();
        var bank = new Bank(async _ => { await open.Task; return new(true, "ok"); });
        var gate = Gate(bank, sessions: 3);

        var charges = Enumerable.Range(0, 20).Select(i => gate.ChargeAsync($"order-{i}", 100, Ct)).ToList();
        bank.Calls.ShouldBe(3);   // the other 17 wait
        open.SetResult();
        await Task.WhenAll(charges);

        bank.Calls.ShouldBe(20);
    }

    private static CardGate Gate(ICardProvider bank, int sessions = 10, int timeoutMs = 30_000) =>
        new(bank, Options.Create(new CardProviderOptions { Sessions = sessions, TimeoutMs = timeoutMs }));

    private sealed class Bank(Func<CancellationToken, Task<CardAnswer>> answer) : ICardProvider
    {
        private int _calls;
        public int Calls => Volatile.Read(ref _calls);

        public Task<CardAnswer> ChargeAsync(string idempotencyKey, decimal amount, CancellationToken ct)
        {
            Interlocked.Increment(ref _calls);
            return answer(ct);
        }
    }
}
