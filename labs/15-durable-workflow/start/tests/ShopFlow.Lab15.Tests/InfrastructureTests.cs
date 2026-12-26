using System.Net;
using System.Net.Http.Json;
using ShopFlow.Drill;
using ShopFlow.Fulfilment;
using ShopFlow.Shop;

namespace ShopFlow.Lab15.Tests;

/// <summary>Green from the start: the neighbours and the test bench work.</summary>
public sealed class InfrastructureTests(LabFixture lab) : FulfilmentTest(lab)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Without_a_key_every_call_charges_the_card()
    {
        await Shop.ChargeAsync("A", 10, idempotencyKey: null, Ct);
        await Shop.ChargeAsync("A", 10, idempotencyKey: null, Ct);
        await Shop.ChargeAsync("B", 10, "k", Ct);
        await Shop.ChargeAsync("B", 10, "k", Ct);
        (Books.Ledger("A").Charges, Books.Ledger("B").Charges).ShouldBe((2, 1));
    }

    [Fact]
    public async Task A_lost_reply_means_the_work_was_done_and_nobody_told_us()
    {
        Books.Trouble("payments", "lose-reply", 1);
        await Should.ThrowAsync<HttpRequestException>(() => Shop.ChargeAsync("C", 10, "c", Ct));
        Books.Ledger("C").Charges.ShouldBe(1);
    }

    [Fact]
    public async Task A_service_that_is_down_did_nothing()
    {
        Books.Trouble("payments", "down", 1);
        (await Http.PostAsJsonAsync("/payments", new MoneyRequest("D", 10), Ct)).StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        Books.Ledger("D").Charges.ShouldBe(0);
    }

    [Fact]
    public async Task Temporal_answers() => (await Lab.Temporal.Connection.CheckHealthAsync()).ShouldBeTrue();

    [Fact]
    public void Three_days_are_the_standard() => FulfilmentPolicy.Standard.Deadline.ShouldBe(TimeSpan.FromDays(3));

    [Fact]
    public void All_releases_have_the_same_name() =>
        new[] { typeof(FulfilmentWorkflow), typeof(Release1), typeof(Release2WithoutPatch), typeof(WithMachineClock) }
            .Select(t => Temporalio.Workflows.WorkflowDefinition.Create(t).Name).Distinct().ShouldBe(["Fulfilment"]);
}
