using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using ShopFlow.ServiceDefaults;
using ShopFlow.Tests;

namespace ShopFlow.Platform.Tests;

/// <summary>The rules for calling a neighbour: who retries, how much time travels with the call, what happens when one is missing.</summary>
public sealed class ServiceCallTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly Guid OrderId = Guid.NewGuid();

    [Fact]
    public async Task The_BFF_does_not_retry_because_another_tier_does()
    {
        var neighbours = new FakeNeighbours(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        using var bff = ServiceHosts.Start("web-bff", services => services.ReplaceNetwork(neighbours)).SignIn("pages.read");

        (await bff.Client.GetAsync($"/web/orders/{OrderId}", Ct)).StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);

        neighbours.Requests.Count.ShouldBe(1);
    }

    [Fact]
    public async Task The_tier_that_retries_repeats_a_failure_and_then_succeeds()
    {
        var calls = 0;
        var neighbours = new FakeNeighbours(_ => new HttpResponseMessage(++calls < 3 ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.NoContent));
        using var ordering = ServiceHosts.Start("ordering", services => services.ReplaceNetwork(neighbours));

        var inventory = ordering.Services.GetRequiredService<Ordering.InventoryClient>();
        (await inventory.ReserveAsync(OrderId, [new("CASE", 1)], Ct)).ShouldBeTrue();

        neighbours.Requests.Count.ShouldBe(3);
    }

    [Fact]
    public async Task A_neighbour_that_says_it_is_full_is_not_asked_again()
    {
        var neighbours = new FakeNeighbours(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) { Headers = { RetryAfter = new(TimeSpan.FromSeconds(1)) } });
        using var ordering = ServiceHosts.Start("ordering", services => services.ReplaceNetwork(neighbours));

        var inventory = ordering.Services.GetRequiredService<Ordering.InventoryClient>();
        await Should.ThrowAsync<HttpRequestException>(() => inventory.ReserveAsync(OrderId, [new("CASE", 1)], Ct));

        neighbours.Requests.Count.ShouldBe(1);
    }

    /// <summary>HttpClient reads the body after all handlers. A connection that breaks in the middle must be repeated too (Lab 19).</summary>
    [Fact]
    public async Task An_answer_that_breaks_off_in_the_middle_is_asked_for_again()
    {
        var calls = 0;
        var neighbours = new FakeNeighbours(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = ++calls == 1 ? new StreamContent(new BrokenStream()) : new StringContent("{}") });
        using var ordering = ServiceHosts.Start("ordering", services => services.ReplaceNetwork(neighbours));

        var inventory = ordering.Services.GetRequiredService<Ordering.InventoryClient>();
        (await inventory.ReserveAsync(OrderId, [new("CASE", 1)], Ct)).ShouldBeTrue();

        neighbours.Requests.Count.ShouldBe(2);
    }

    [Fact]
    public async Task What_is_left_of_the_time_budget_travels_with_every_call()
    {
        var neighbours = new FakeNeighbours(Shop);
        using var bff = ServiceHosts.Start("web-bff", services => services.ReplaceNetwork(neighbours)).SignIn("pages.read");
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/web/orders/{OrderId}") { Headers = { { RequestBudget.Header, "700" } } };

        await bff.Client.SendAsync(request, Ct);

        neighbours.Requests.Count.ShouldBeGreaterThan(0);
        neighbours.Requests.ShouldAllBe(r => r.BudgetMs <= 700);   // less than the 2000 and 800 ms the BFF would allow by itself
    }

    [Fact]
    public async Task A_request_whose_budget_is_spent_ends_with_504()
    {
        using var bff = ServiceHosts.Start("web-bff", services => services.ReplaceNetwork(new Silence())).SignIn("pages.read");
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/web/orders/{OrderId}") { Headers = { { RequestBudget.Header, "0" } } };

        (await bff.Client.SendAsync(request, Ct)).StatusCode.ShouldBe(HttpStatusCode.GatewayTimeout);
    }

    [Theory, InlineData("catalog", "products"), InlineData("inventory", "stock")]
    public async Task The_order_page_names_the_section_it_could_not_get(string dead, string section)
    {
        using var bff = ServiceHosts.Start("web-bff", services => services.ReplaceNetwork(new FakeNeighbours(address =>
            address.Host == dead ? throw new HttpRequestException("connection refused") : Shop(address)))).SignIn("pages.read");

        var response = await bff.Client.GetAsync($"/web/orders/{OrderId}", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.CacheControl!.NoStore.ShouldBeTrue();
        var page = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        page.GetProperty("total").GetDecimal().ShouldBe(500_000);
        page.GetProperty("missing").EnumerateArray().ShouldHaveSingleItem().GetProperty("section").GetString().ShouldBe(section);
    }

    private static HttpResponseMessage Shop(Uri address) => new(HttpStatusCode.OK)
    {
        Content = JsonContent.Create<object>(address.Host switch
        {
            "ordering" => new { id = OrderId, status = "Pending", total = 500_000, placedAt = DateTimeOffset.UtcNow, lines = new[] { new { sku = "CASE", quantity = 2, unitPrice = 250_000 } } },
            "catalog" => new[] { new { sku = "CASE", name = "Phone case" } },
            _ => new[] { new { sku = "CASE", available = 998 } },
        }),
    };

    private sealed class BrokenStream : MemoryStream
    {
        public override Task CopyToAsync(Stream destination, int bufferSize, CancellationToken ct) => throw new IOException("connection reset");
    }

    /// <summary>Accepts the call and never answers.</summary>
    private sealed class Silence : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            await Task.Delay(Timeout.Infinite, ct);
            throw new UnreachableException();
        }
    }
}
