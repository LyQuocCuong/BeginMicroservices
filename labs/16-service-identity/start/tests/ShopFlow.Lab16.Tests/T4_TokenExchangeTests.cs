using System.Net;
using Microsoft.Extensions.DependencyInjection;
using ShopFlow.Identity;
using ShopFlow.Payment;

namespace ShopFlow.Lab16.Tests;

/// <summary>TODO 6: work for a user.</summary>
public sealed class T4_TokenExchangeTests(LabFixture lab)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<string> ExchangeAsync(string token)
    {
        await using var scope = lab.Ordering.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<TokenClient>().OnBehalfOfAsync(token, "payment", "payments.refund", Ct);
    }

    [Fact]
    public async Task The_new_token_is_about_the_same_user_and_opens_only_Payment()
    {
        var before = await lab.SignInAsync("nam");
        var (old, issued) = (Claims.Of(before), Claims.Of(await ExchangeAsync(before)));

        issued.Text("sub").ShouldBe(old.Text("sub"));
        issued.Text("azp").ShouldBe("ordering");
        issued.List("aud").ShouldBe(["payment"]);        // "shopflow" is gone as well
        issued.Text("scope").ShouldBe("payments.refund");
        issued.Number("exp").ShouldBeLessThanOrEqualTo(old.Number("exp"));   // an exchange does not extend anything
    }

    [Fact]
    public async Task An_accountant_refunds_and_the_book_knows_the_person_and_the_service()
    {
        var token = await lab.SignInAsync("nam");
        (await lab.Ordering.CreateClient().SendAsync(HttpMethod.Post, "/orders/SF-1004/refund", token)).StatusCode.ShouldBe(HttpStatusCode.OK);

        var payment = lab.Payment.Services.GetRequiredService<PaymentBook>().All.Single(p => p.OrderId == "SF-1004");
        payment.RefundedBy.ShouldBe(Claims.Of(token).Text("sub"));
        payment.RefundedThrough.ShouldBe("ordering");
    }

    [Fact]
    public async Task A_customer_does_not_get_money_back_by_asking_Ordering()
    {
        (await lab.Ordering.CreateClient().SendAsync(HttpMethod.Post, "/orders/SF-1005/refund", await lab.SignInAsync("lan"))).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        lab.Payment.Services.GetRequiredService<PaymentBook>().All.Single(p => p.OrderId == "SF-1005").RefundedBy.ShouldBeNull();
    }

    [Fact]
    public async Task After_the_session_has_ended_nothing_is_exchanged_any_more()
    {
        var token = await lab.SignInAsync("nam");
        await lab.EndSessionAsync(token);
        var refund = await lab.Ordering.CreateClient().SendAsync(HttpMethod.Post, "/orders/SF-1006/refund", token);
        refund.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Exchanging_the_token_of_a_service_does_not_make_it_a_person()
    {
        // Keycloak agrees, and the new token even has a scope the old one did not have. The role of a person is what is missing.
        var token = await ExchangeAsync(await lab.TokenOfServiceAsync("notification", "orders.contact"));
        Claims.Of(token).Text("scope").ShouldBe("payments.refund");
        (await lab.Payment.CreateClient().SendAsync(HttpMethod.Post, "/payments/SF-1007/refund", token)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }
}
