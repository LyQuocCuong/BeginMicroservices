using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;

namespace ShopFlow.Lab16.Tests;

/// <summary>TODO 1 and 2: who gets through the door at all.</summary>
public sealed class T1_AudienceTests(LabFixture lab)
{
    private readonly HttpClient _payment = lab.Payment.CreateClient();

    [Fact]
    public async Task The_token_of_Notification_is_worthless_at_Payment() =>
        (await _payment.SendAsync(HttpMethod.Post, "/payments/SF-1001/refund", await lab.TokenOfServiceAsync("notification", "orders.contact"))).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

    [Fact]
    public async Task The_token_of_a_user_is_worthless_at_Payment_even_for_an_accountant() =>
        (await _payment.SendAsync(HttpMethod.Post, "/payments/SF-1001/refund", await lab.SignInAsync("nam"))).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

    [Fact]
    public async Task Notification_still_gets_what_it_needs_from_Ordering() =>
        (await lab.Ordering.CreateClient().SendAsync(HttpMethod.Get, "/orders/SF-1001/contact", await lab.TokenOfServiceAsync("notification", "orders.contact"))).StatusCode.ShouldBe(HttpStatusCode.OK);

    [Theory]
    [InlineData("payment", "at+jwt", HttpStatusCode.OK)]
    [InlineData("shopflow", "at+jwt", HttpStatusCode.Unauthorized)]
    [InlineData("payment", "JWT", HttpStatusCode.Unauthorized)]   // the type of an ID token
    public async Task Audience_and_type_are_checked(string audience, string type, HttpStatusCode expected)
    {
        await using var service = await ForgedIssuer.StartAsync(app => app.MapGet("/", () => "in"));
        (await service.GetTestClient().SendAsync(HttpMethod.Get, "/", ForgedIssuer.Token(audience, type: type))).StatusCode.ShouldBe(expected);
    }

    [Fact]
    public async Task An_endpoint_without_any_policy_is_closed()
    {
        await using var service = await ForgedIssuer.StartAsync(app => app.MapGet("/new", () => "forgotten"));
        (await service.GetTestClient().SendAsync(HttpMethod.Get, "/new", token: null)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }
}
