using System.Net;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ShopFlow.Lab16.Tests;

/// <summary>Keycloak is away. Who has a token gets in, because the check needs only the public key. Nobody gets a new token.</summary>
public sealed class T6_KeycloakAwayTests(LabFixture lab)
{
    [Fact]
    public async Task A_refund_says_try_again_and_does_not_fall_back_to_the_token_of_the_user()
    {
        await using var ordering = lab.OrderingThatCalls(lab.Payment.Server.CreateHandler, authority: "http://127.0.0.1:1/realms/shopflow")
            .WithWebHostBuilder(host => host.ConfigureTestServices(services => services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                ForgedIssuer.Trust(options);   // the key was read while Keycloak was still there
                options.TokenValidationParameters.ValidIssuer = ForgedIssuer.Name;
            })));
        var token = ForgedIssuer.Token(audience: "ordering", scope: "orders.write", roles: ["accountant"], azp: "shop-web");

        var refund = await ordering.CreateClient().SendAsync(HttpMethod.Post, "/orders/SF-1008/refund", token);

        refund.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        refund.Headers.RetryAfter.ShouldNotBeNull();
    }
}
