using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using ShopFlow.Identity;

namespace ShopFlow.Lab16.Tests;

/// <summary>Break and fix: services that look protected. They check signature, issuer and expiry, and still give money to the wrong caller.</summary>
public sealed class BreakTests(LabFixture lab)
{
    /// <summary>A service with the usual checks (signature, issuer, expiry, audience) and one endpoint.</summary>
    private async Task<WebApplication> ServiceAsync(string audience, Func<ClaimsPrincipal, bool> trusts, string path, Func<string, Task<IResult>> refund)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
        builder.WebHost.UseTestServer();
        builder.Services.AddAuthentication().AddJwtBearer(options => (options.Authority, options.Audience, options.RequireHttpsMetadata, options.MapInboundClaims) = (lab.Authority, audience, false, false));
        builder.Services.AddAuthorization();
        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapPost(path, refund).RequireAuthorization(policy => policy.RequireAssertion(context => trusts(context.User)));
        await app.StartAsync(TestContext.Current.CancellationToken);
        return app;
    }

    private static Task<IResult> Pay(string id) => Task.FromResult(Results.Ok(id));

    [Fact]
    public async Task One_audience_for_everybody_lets_Notification_give_money_back()
    {
        await using var payment = await ServiceAsync("shopflow", user => user.Identity!.IsAuthenticated, "/payments/{id}/refund", Pay);
        var refund = await payment.GetTestClient().SendAsync(HttpMethod.Post, "/payments/SF-1001/refund", await lab.TokenOfServiceAsync("notification", "orders.contact"));
        refund.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Trusting_Ordering_lets_a_customer_take_money_back()
    {
        // The confused deputy. Payment trusts Ordering. Ordering asks with its OWN token, for whoever comes along.
        await using var payment = await ServiceAsync("payment", user => user.CallingService() == "ordering" && user.HasScope("payments.refund"), "/payments/{id}/refund", Pay);
        await using var ordering = await ServiceAsync("ordering", user => user.HasScope("orders.write"), "/orders/{id}/refund", async id =>
        {
            var answer = await payment.GetTestClient().SendAsync(HttpMethod.Post, $"/payments/{id}/refund", await lab.TokenOfServiceAsync("ordering", "payments.refund"));
            return Results.StatusCode((int)answer.StatusCode);
        });

        var lan = await lab.SignInAsync("lan");   // a customer
        (await ordering.GetTestClient().SendAsync(HttpMethod.Post, "/orders/SF-1001/refund", lan)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await lab.Ordering.CreateClient().SendAsync(HttpMethod.Post, "/orders/SF-1009/refund", lan)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }
}
