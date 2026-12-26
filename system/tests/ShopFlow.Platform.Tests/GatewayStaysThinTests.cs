using System.Net;

namespace ShopFlow.Platform.Tests;

/// <summary>A gateway that knows what an order is becomes the monolith again (Lab 06).</summary>
public sealed class GatewayStaysThinTests
{
    [Fact]
    public void The_gateway_references_no_service_and_no_contract() =>
        typeof(Gateway.ClientDirectory).Assembly.GetReferencedAssemblies().Select(a => a.Name!)
            .Where(name => name.StartsWith("ShopFlow.")).ShouldBe(["ShopFlow.ServiceDefaults"]);

    [Fact]
    public async Task An_unknown_api_key_is_refused_and_not_treated_as_anonymous()
    {
        using var gateway = ServiceHosts.Start("gateway");
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/products") { Headers = { { "X-Api-Key", "typo" } } };

        (await gateway.Client.SendAsync(request, TestContext.Current.CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Without_Redis_the_limit_still_holds()
    {
        using var gateway = ServiceHosts.Start("gateway");

        var answers = await Task.WhenAll(Enumerable.Range(0, 60).Select(_ => gateway.Client.GetAsync("/api/products", TestContext.Current.CancellationToken)));

        answers.ShouldContain(a => a.StatusCode == HttpStatusCode.TooManyRequests);   // 20 per second without a key
        answers.ShouldContain(a => a.StatusCode != HttpStatusCode.TooManyRequests);
    }
}
