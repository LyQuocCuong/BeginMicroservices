using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using ShopFlow.Gateway;

namespace ShopFlow.Lab06.Tests;

/// <summary>The gateway routes and protects. Everything it knows about orders is something five teams must queue for.</summary>
public sealed class GatewayStaysThinTests : IAsyncLifetime
{
    private LocalShop _shop = null!;

    public async ValueTask InitializeAsync() => _shop = await LocalShop.StartAsync();
    public ValueTask DisposeAsync() => _shop.DisposeAsync();

    [Fact]
    public void The_gateway_neither_reads_bodies_nor_knows_the_types_of_a_service()
    {
        var references = typeof(GatewayApp).Assembly.GetReferencedAssemblies().Select(a => a.Name!).ToArray();

        references.ShouldNotContain("System.Text.Json");
        references.ShouldNotContain(name => name.StartsWith("ShopFlow."));
    }

    [Fact]
    public void Routes_point_to_whole_services_not_to_single_use_cases()
    {
        var routes = new ConfigurationBuilder().SetBasePath(AppContext.BaseDirectory).AddJsonFile("appsettings.json").Build()
            .GetSection("ReverseProxy:Routes").GetChildren().ToArray();

        foreach (var route in routes)
        {
            route["Match:Path"].ShouldNotBeNull().ShouldEndWith("/{**rest}");
            route.GetSection("Match").GetChildren().Select(m => m.Key).ShouldBe(["Path"]);
        }
        routes.Select(route => route["ClusterId"]).ShouldBeUnique();
    }

    [Fact]
    public async Task The_free_shipping_rule_gives_the_same_answer_through_every_door()
    {
        var gateway = await _shop.AddGatewayAsync();

        await FeeShouldBeAsync(orderId: 1, fee: 0m);        // 550,000: ships for free
        await FeeShouldBeAsync(orderId: 9, fee: 30_000m);   // 300,000: does not

        async Task FeeShouldBeAsync(int orderId, decimal fee)
        {
            (await FeeAsync($"{gateway}/api/orders/{orderId}")).ShouldBe(fee, "partner API");
            (await FeeAsync($"{gateway}/web/orders/{orderId}")).ShouldBe(fee, "web shop");
        }
    }

    [Fact]
    public async Task Break_and_fix_a_promotion_in_the_gateway_gives_two_answers_for_one_order()
    {
        // "Only this December: free shipping from 300,000. The gateway is the quickest place." The BFF does not pass by there.
        var gateway = await _shop.AddGatewayAsync(extra: app => app.Use(DecemberPromotionAsync));

        (await FeeAsync($"{gateway}/api/orders/9")).ShouldBe(0m);
        (await FeeAsync($"{gateway}/web/orders/9")).ShouldBe(30_000m);
    }

    private async Task<decimal> FeeAsync(string url) => (await _shop.GetJsonAsync(url)).GetProperty("shippingFee").GetDecimal();

    private static async Task DecemberPromotionAsync(HttpContext context, RequestDelegate next)
    {
        if (!context.Request.Path.StartsWithSegments("/api/orders")) { await next(context); return; }
        var original = context.Response.Body;
        using var buffer = new MemoryStream();
        context.Response.Body = buffer;
        await next(context);
        context.Response.Body = original;
        var order = JsonNode.Parse(buffer.ToArray())!;
        if (order["total"]!.GetValue<decimal>() >= 300_000m) order["shippingFee"] = 0;
        context.Response.ContentLength = null;
        await context.Response.WriteAsync(order.ToJsonString());
    }
}
