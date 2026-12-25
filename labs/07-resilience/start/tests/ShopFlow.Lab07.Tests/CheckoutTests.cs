using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using ShopFlow.Ordering;

namespace ShopFlow.Lab07.Tests;

public sealed class CheckoutTests(PostgresFixture postgres) : ShopTest(postgres)
{
    private static readonly (string, string)[] Impatient = [("PaymentCall:AttemptTimeoutMs", "200")];

    private async Task<OrderStatus?> StatusAsync(string ordering, Guid id)
    {
        var response = await GetAsync($"{ordering}/orders/{id}");
        return response.IsSuccessStatusCode ? (await response.Content.ReadFromJsonAsync<Order>(Ct))!.Status : null;
    }

    [Fact]
    public async Task With_a_healthy_bank_the_order_is_paid()
    {
        var ordering = await StartOrderingAsync(await StartPaymentAsync(), settings: ("Ordering:HoldConnection", "true"));
        var web = await StartWebAsync(ordering.Urls.Single());

        (await CheckoutAsync(web)).StatusCode.ShouldBe(HttpStatusCode.Created);
        (await GetAsync(web)).StatusCode.ShouldBe(HttpStatusCode.OK);
        Bank.Charges.ShouldBe(1);
    }

    /// <summary>The Friday incident with a pool of 2: a slow bank, and the HOME page is gone.</summary>
    [Fact]
    public async Task Incident_checkouts_that_wait_for_the_bank_take_the_home_page_down()
    {
        var ordering = await StartOrderingAsync(await StartPaymentAsync(), poolSize: 2, waitSeconds: 3, ("Ordering:HoldConnection", "true"));
        var web = await StartWebAsync(ordering.Urls.Single(), ("Web:BudgetMs", "0"));
        Bank.Hold();
        var checkouts = new[] { CheckoutAsync(web), CheckoutAsync(web) };
        await Bank.ArrivedAsync(2, Ct);

        (await GetAsync(web)).StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);

        Bank.Release();
        foreach (var checkout in await Task.WhenAll(checkouts)) checkout.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await GetAsync(web)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Saving_first_keeps_the_home_page_alive_while_the_bank_is_slow()
    {
        var ordering = await StartOrderingAsync(await StartPaymentAsync(), poolSize: 2);
        var web = await StartWebAsync(ordering.Urls.Single());
        Bank.Hold();
        var checkouts = new[] { CheckoutAsync(web), CheckoutAsync(web), CheckoutAsync(web) };
        await Bank.ArrivedAsync(3, Ct);

        (await GetAsync(web)).StatusCode.ShouldBe(HttpStatusCode.OK);

        Bank.Release();
        foreach (var checkout in await Task.WhenAll(checkouts)) checkout.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task When_the_bank_is_slow_the_order_is_accepted_and_paid_later()
    {
        var app = await StartOrderingAsync(await StartPaymentAsync(), settings: Impatient);
        var (ordering, id) = (app.Urls.Single(), Guid.NewGuid());
        Bank.Hold();

        (await OrderAsync(ordering, id)).StatusCode.ShouldBe(HttpStatusCode.Accepted);
        (await StatusAsync(ordering, id)).ShouldBe(OrderStatus.PendingPayment);

        Bank.Release();
        await app.Services.GetRequiredService<PendingPayments>().RunOnceAsync(TimeSpan.Zero, Ct);
        (await StatusAsync(ordering, id)).ShouldBe(OrderStatus.Paid);
        Bank.Charges.ShouldBe(1);   // the first attempt went through after all: same id, same charge
    }

    [Fact]
    public async Task A_declined_card_is_not_a_pending_payment()
    {
        var ordering = (await StartOrderingAsync(await StartPaymentAsync())).Urls.Single();
        var id = Guid.NewGuid();

        (await OrderAsync(ordering, id, Payment.SimulatedCardProvider.CardLimit + 1)).StatusCode.ShouldBe(HttpStatusCode.PaymentRequired);
        (await StatusAsync(ordering, id)).ShouldBe(OrderStatus.Declined);
    }

    [Fact]
    public async Task The_same_checkout_twice_is_one_order_and_one_charge()
    {
        var ordering = (await StartOrderingAsync(await StartPaymentAsync())).Urls.Single();
        var id = Guid.NewGuid();

        (await OrderAsync(ordering, id)).StatusCode.ShouldBe(HttpStatusCode.Created);
        (await OrderAsync(ordering, id)).StatusCode.ShouldBe(HttpStatusCode.OK);
        Bank.Calls.ShouldBe(1);
    }
}
