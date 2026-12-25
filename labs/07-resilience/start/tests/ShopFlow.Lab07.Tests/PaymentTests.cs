using System.Net;
using System.Net.Http.Json;
using ShopFlow.Payment;

namespace ShopFlow.Lab07.Tests;

public sealed class PaymentTests(PostgresFixture postgres) : ShopTest(postgres)
{
    [Fact]
    public async Task A_charge_is_stored_and_can_be_looked_up()
    {
        var (payment, order) = (await StartPaymentAsync(), Guid.NewGuid());

        (await PayAsync(payment, order)).StatusCode.ShouldBe(HttpStatusCode.OK);

        (await GetAsync($"{payment}/payments/{order}")).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await GetAsync($"{payment}/payments/{Guid.NewGuid()}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_card_over_its_limit_is_declined()
    {
        var payment = await StartPaymentAsync();
        (await PayAsync(payment, Guid.NewGuid(), SimulatedCardProvider.CardLimit + 1)).StatusCode.ShouldBe(HttpStatusCode.PaymentRequired);
        Bank.Charges.ShouldBe(0);
    }

    [Fact]
    public async Task The_caller_gave_up_and_asks_again_but_the_card_is_charged_once()
    {
        var (payment, order) = (await StartPaymentAsync(), Guid.NewGuid());
        Bank.Hold();
        using var impatient = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var first = PayAsync(payment, order, ct: impatient.Token);
        await Bank.ArrivedAsync(1, Ct);
        impatient.Cancel();                                   // the caller's timeout: it does not know what happened
        await Should.ThrowAsync<OperationCanceledException>(() => first);
        Bank.Release();

        var second = await PayAsync(payment, order);

        second.StatusCode.ShouldBe(HttpStatusCode.OK);
        Bank.Charges.ShouldBe(1);
    }

    [Fact]
    public async Task Two_attempts_at_the_same_moment_get_the_same_receipt()
    {
        var (payment, order) = (await StartPaymentAsync(), Guid.NewGuid());
        Bank.Hold();
        var both = new[] { PayAsync(payment, order), PayAsync(payment, order) };
        await Bank.ArrivedAsync(2, Ct);                       // both found no payment in the database, both ask the bank
        Bank.Release();

        var receipts = new List<string>();
        foreach (var response in await Task.WhenAll(both)) receipts.Add((await response.Content.ReadFromJsonAsync<Payment.Payment>(Ct))!.Receipt);

        receipts.Distinct().Count().ShouldBe(1);
        Bank.Charges.ShouldBe(1);
    }

    [Fact]
    public async Task The_same_order_with_another_amount_is_refused()
    {
        var (payment, order) = (await StartPaymentAsync(), Guid.NewGuid());
        await PayAsync(payment, order, 100);

        (await PayAsync(payment, order, 250)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        Bank.Charges.ShouldBe(1);
    }

    [Fact]
    public async Task When_the_waiting_line_is_full_the_answer_is_an_immediate_no()
    {
        var payment = await StartPaymentAsync(("Payment:Sessions", "1"), ("Payment:MaxWaiting", "1"));
        Bank.Hold();
        var atTheBank = PayAsync(payment, Guid.NewGuid());
        await Bank.ArrivedAsync(1, Ct);
        // Two more: one may wait, the other must be sent away, whichever arrives first.
        var others = new[] { PayAsync(payment, Guid.NewGuid()), PayAsync(payment, Guid.NewGuid()) };

        var refused = await await Task.WhenAny(others).WaitAsync(TimeSpan.FromSeconds(10), Ct);

        refused.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        refused.Headers.RetryAfter.ShouldNotBeNull();
        Bank.Release();
        (await atTheBank).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await Task.WhenAll(others)).Count(r => r.IsSuccessStatusCode).ShouldBe(1);
    }

    [Fact]
    public async Task Whoever_runs_out_of_time_leaves_the_line_and_never_reaches_the_bank()
    {
        var payment = await StartPaymentAsync(("Payment:Sessions", "1"));
        Bank.Hold();
        var atTheBank = PayAsync(payment, Guid.NewGuid());
        await Bank.ArrivedAsync(1, Ct);

        var expired = await PayAsync(payment, Guid.NewGuid(), budgetMs: 100).WaitAsync(TimeSpan.FromSeconds(10), Ct);
        expired.StatusCode.ShouldBe(HttpStatusCode.GatewayTimeout);

        Bank.Release();
        await atTheBank;
        await PayAsync(payment, Guid.NewGuid());              // the next in line gets the session
        Bank.Calls.ShouldBe(2);
    }

    /// <summary>Break 2 in small: this is the work that keeps an overloaded service busy after the cause has gone.</summary>
    [Fact]
    public async Task Break_without_a_deadline_the_bank_is_asked_for_a_customer_who_has_left()
    {
        var payment = await StartPaymentAsync(("Payment:Sessions", "1"), ("Payment:DropExpired", "false"), ("Payment:MaxWaiting", "0"));
        Bank.Hold();
        var atTheBank = PayAsync(payment, Guid.NewGuid());
        await Bank.ArrivedAsync(1, Ct);
        using var leaves = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var customer = PayAsync(payment, Guid.NewGuid(), ct: leaves.Token);
        await WaitingAsync(payment, 1);
        leaves.Cancel();
        await Should.ThrowAsync<OperationCanceledException>(() => customer);

        Bank.Release();
        await atTheBank;
        await Bank.ArrivedAsync(1, Ct);   // a session is spent on an answer nobody will read
        Bank.Calls.ShouldBe(2);
    }

    private async Task WaitingAsync(string payment, int count)
    {
        while ((await (await GetAsync($"{payment}/stats")).Content.ReadFromJsonAsync<PaymentStats>(Ct))!.Waiting < count) await Task.Yield();
    }
}
