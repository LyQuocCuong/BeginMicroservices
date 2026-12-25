using System.Net;
using ShopFlow.Gateway;

namespace ShopFlow.Lab06.Tests;

public sealed class RoutingAndIdentityTests : IAsyncLifetime
{
    private LocalShop _shop = null!;

    public async ValueTask InitializeAsync() => _shop = await LocalShop.StartAsync();
    public ValueTask DisposeAsync() => _shop.DisposeAsync();

    [Fact]
    public async Task Orders_are_reachable_through_the_gateway()
    {
        var gateway = await _shop.AddGatewayAsync();

        (await _shop.GetJsonAsync($"{gateway}/api/orders/1")).GetProperty("id").GetInt32().ShouldBe(1);
    }

    [Fact]
    public async Task One_address_reaches_every_service_the_browser_needs()
    {
        var gateway = await _shop.AddGatewayAsync();

        (await _shop.GetJsonAsync($"{gateway}/api/products?skus=SKU-001,SKU-002")).GetArrayLength().ShouldBe(2);
        (await _shop.GetJsonAsync($"{gateway}/web/orders/1")).GetProperty("id").GetInt32().ShouldBe(1);
    }

    [Fact]
    public async Task A_service_that_has_no_route_is_not_reachable()
    {
        var gateway = await _shop.AddGatewayAsync();

        (await _shop.GetAsync($"{gateway}/api/shipments/1")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await _shop.GetAsync($"{gateway}/chaos/fail")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_service_gets_the_client_id_from_the_gateway_and_never_the_key()
    {
        var gateway = await EchoingGatewayAsync();

        var seen = await _shop.GetJsonAsync($"{gateway}/api/orders/1");

        seen.GetProperty("X-Client-Id").GetString().ShouldBe("acme");
        seen.TryGetProperty("X-Api-Key", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task A_caller_cannot_claim_to_be_somebody_else()
    {
        var gateway = await EchoingGatewayAsync();

        using var response = await _shop.GetAsync($"{gateway}/api/orders/1", LocalShop.Acme, ("X-Client-Id", "globex"));

        var seen = await response.Content.ReadAsStringAsync(LocalShop.Ct);
        seen.ShouldContain("acme");
        seen.ShouldNotContain("globex");
    }

    [Fact]
    public async Task An_unknown_key_is_refused()
    {
        var gateway = await _shop.AddGatewayAsync();

        (await _shop.GetAsync($"{gateway}/api/orders/1", "not-a-key")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    private Task<string> EchoingGatewayAsync() => _shop.AddGatewayAsync(LimitStore.Off,
        ["--ReverseProxy:Clusters:ordering:Destinations:one:Address", _shop.Echo]);
}
