using System.Net;
using Microsoft.Extensions.DependencyInjection;
using ShopFlow.Identity;
using ShopFlow.Ordering;

namespace ShopFlow.Lab16.Tests;

/// <summary>TODO 5: work without a user.</summary>
public sealed class T3_OwnTokenTests(LabFixture lab)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_report_runs_without_a_user()
    {
        await using var scope = lab.Ordering.Services.CreateAsyncScope();
        (await scope.ServiceProvider.GetRequiredService<RefundReport>().TotalRefundedAsync(Ct)).ShouldBeGreaterThanOrEqualTo(0);
    }

    [Fact]
    public async Task The_token_is_about_the_service_and_can_only_read()
    {
        await using var scope = lab.Ordering.Services.CreateAsyncScope();
        var claims = Claims.Of(await scope.ServiceProvider.GetRequiredService<TokenClient>().AsMyselfAsync("payments.read", Ct));
        claims.Text("azp").ShouldBe("ordering");
        claims.Text("scope").ShouldBe("payments.read");
        claims.List("roles").ShouldBeEmpty();
    }

    [Fact]
    public async Task Ordering_alone_cannot_give_money_back()
    {
        await using var scope = lab.Ordering.Services.CreateAsyncScope();
        var token = await scope.ServiceProvider.GetRequiredService<TokenClient>().AsMyselfAsync("payments.refund", Ct);
        (await lab.Payment.CreateClient().SendAsync(HttpMethod.Post, "/payments/SF-1003/refund", token)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task A_scope_nobody_gave_us_is_refused_by_Keycloak()
    {
        await using var scope = lab.Ordering.Services.CreateAsyncScope();
        var refused = await Should.ThrowAsync<TokenRefusedException>(() => scope.ServiceProvider.GetRequiredService<TokenClient>().AsMyselfAsync("orders.contact", Ct));
        refused.IsOurMistake.ShouldBeTrue();
    }
}
