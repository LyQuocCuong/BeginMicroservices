using System.Net;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using ShopFlow.Payment;

namespace ShopFlow.Lab16.Tests;

/// <summary>TODO 3 and 4: the scope says what the SERVICE may ask for, the role says what the PERSON may do.</summary>
public sealed class T2_PermissionTests : IAsyncDisposable
{
    private readonly WebApplicationFactory<PaymentBook> _payment = new WebApplicationFactory<PaymentBook>().WithWebHostBuilder(host =>
        host.ConfigureTestServices(services => services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
        {
            ForgedIssuer.Trust(options);
            options.TokenValidationParameters.ValidIssuer = ForgedIssuer.Name;
        })));

    [Theory]
    [InlineData("payments.refund", "accountant", HttpStatusCode.OK)]
    [InlineData("payments.refund", "customer", HttpStatusCode.Forbidden)]
    [InlineData("payments.refund", null, HttpStatusCode.Forbidden)]               // a service on its own account
    [InlineData("payments.read", "accountant", HttpStatusCode.Forbidden)]
    [InlineData("payments.read payments.refund", "accountant", HttpStatusCode.OK)]
    [InlineData("payments.refunds", "accountant", HttpStatusCode.Forbidden)]      // looks similar
    public async Task A_refund_needs_both(string scope, string? role, HttpStatusCode expected) =>
        (await _payment.CreateClient().SendAsync(HttpMethod.Post, "/payments/SF-1002/refund",
            ForgedIssuer.Token(scope: scope, roles: role is null ? [] : [role]))).StatusCode.ShouldBe(expected);

    [Fact]
    public async Task Reading_needs_its_own_scope()
    {
        var client = _payment.CreateClient();
        (await client.SendAsync(HttpMethod.Get, "/payments", ForgedIssuer.Token(scope: "payments.refund"))).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await client.SendAsync(HttpMethod.Get, "/payments", ForgedIssuer.Token(scope: "payments.read"))).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    public ValueTask DisposeAsync() => _payment.DisposeAsync();
}
