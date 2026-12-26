using ShopFlow.Fulfilment;
using Temporalio.Exceptions;
using Temporalio.Testing;

namespace ShopFlow.Lab15.Tests;

/// <summary>Activities alone, without a server: ActivityEnvironment plays the part of the worker.</summary>
public sealed class T1_ActivityTests(LabFixture lab) : FulfilmentTest(lab)
{
    private FulfilmentActivities Activities => new(Shop);

    [Fact]
    public async Task The_second_attempt_does_not_charge_again()
    {
        Books.Trouble("payments", "lose-reply", 1);
        await Should.ThrowAsync<HttpRequestException>(() => new ActivityEnvironment().RunAsync(() => Activities.ChargeAsync("A", 500)));
        await new ActivityEnvironment().RunAsync(() => Activities.ChargeAsync("A", 500));
        Books.Ledger("A").Charges.ShouldBe(1);
    }

    [Fact]
    public async Task A_declined_card_is_an_answer_so_it_is_not_retried()
    {
        var e = await Should.ThrowAsync<ApplicationFailureException>(() => new ActivityEnvironment().RunAsync(() => Activities.ChargeAsync("no-money", 500)));
        (e.Message, e.ErrorType, e.NonRetryable).ShouldBe(("Card declined", "Refused", true));
    }

    [Fact]
    public async Task Out_of_stock_is_an_answer_too()
    {
        Books.SetStock("PHONE", 0);
        var e = await Should.ThrowAsync<ApplicationFailureException>(() => new ActivityEnvironment().RunAsync(() => Activities.ReserveStockAsync("B", "PHONE", 1)));
        e.NonRetryable.ShouldBeTrue();
    }

    [Fact]
    public async Task A_payment_service_that_is_down_is_not_an_answer()
    {
        Books.Trouble("payments", "down", 1);
        await Should.ThrowAsync<HttpRequestException>(() => new ActivityEnvironment().RunAsync(() => Activities.ChargeAsync("C", 500)));
    }
}
