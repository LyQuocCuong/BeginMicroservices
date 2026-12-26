using System.Net;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using ShopFlow.Identity;
using ShopFlow.Payment;

namespace ShopFlow.Lab16.Tests;

/// <summary>Green from the start: what ASP.NET Core and the realm do without your help.</summary>
public sealed class InfrastructureTests(LabFixture lab)
{
    [Fact]
    public async Task Without_a_token_nobody_gets_a_refund() =>
        (await lab.Payment.CreateClient().SendAsync(HttpMethod.Post, "/payments/SF-1001/refund", token: null)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

    [Fact]
    public async Task Health_is_open() =>
        (await lab.Payment.CreateClient().SendAsync(HttpMethod.Get, "/health", token: null)).StatusCode.ShouldBe(HttpStatusCode.OK);

    [Theory]
    [InlineData(ForgedIssuer.Name, -10, false)]                 // expired, longer ago than the five minutes of tolerance
    [InlineData("http://somebody.else/realms/shopflow", 5, false)]
    [InlineData(ForgedIssuer.Name, 5, true)]                    // right name of the key, wrong key
    public async Task Expired_foreign_or_forged_tokens_are_refused(string issuer, int minutes, bool stranger)
    {
        await using var payment = new WebApplicationFactory<PaymentBook>().WithWebHostBuilder(host => host.ConfigureTestServices(services =>
            services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                ForgedIssuer.Trust(options);
                options.TokenValidationParameters.ValidIssuer = ForgedIssuer.Name;
                options.TokenValidationParameters.ValidAudiences = ["payment", "shopflow"];
            })));
        var token = ForgedIssuer.Token(scope: "payments.refund", roles: ["accountant"], issuer: issuer, minutes: minutes, strangerSigns: stranger);
        (await payment.CreateClient().SendAsync(HttpMethod.Post, "/payments/SF-1001/refund", token)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("invalid_scope", true)]
    [InlineData("invalid_client", true)]
    [InlineData("invalid_request", false)]
    public void Refusals_are_told_apart(string error, bool ours) => new TokenRefusedException(error, null).IsOurMistake.ShouldBe(ours);
}
