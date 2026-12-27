using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ShopFlow.Tests;

namespace ShopFlow.Platform.Tests;

/// <summary>The page "my orders" lives on a read model that can be late or away. The customer must be able to tell the difference.</summary>
public sealed class HistoryPageTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly Guid OrderId = Guid.NewGuid();

    [Fact]
    public async Task One_call_brings_all_orders_and_one_more_the_names()
    {
        var neighbours = new FakeNeighbours(Shop(behind: false));
        using var bff = ServiceHosts.Start("web-bff", services => services.ReplaceNetwork(neighbours)).SignIn("pages.read");

        var response = await bff.Client.GetAsync($"/web/my/orders?orderId={OrderId}&version=1", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.CacheControl.ShouldBeNull();
        var order = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("orders").EnumerateArray().ShouldHaveSingleItem();
        order.GetProperty("lines")[0].GetProperty("name").GetString().ShouldBe("Phone case");
        neighbours.Requests.Select(r => r.Address.PathAndQuery)
            .ShouldBe([$"/my/orders?orderId={OrderId}&version=1", "/products?skus=CASE"]);
    }

    [Fact]
    public async Task A_history_that_is_behind_says_so_and_is_not_cached()
    {
        using var bff = ServiceHosts.Start("web-bff", services => services.ReplaceNetwork(new FakeNeighbours(Shop(behind: true)))).SignIn("pages.read");

        var response = await bff.Client.GetAsync($"/web/my/orders?orderId={OrderId}", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.CacheControl!.NoStore.ShouldBeTrue();
        (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("behind").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task Without_the_Catalog_the_history_is_shown_without_names()
    {
        using var bff = ServiceHosts.Start("web-bff", services => services.ReplaceNetwork(new FakeNeighbours(address =>
            address.Host == "catalog" ? throw new HttpRequestException("connection refused") : Shop(behind: false)(address)))).SignIn("pages.read");

        var page = await bff.Client.GetFromJsonAsync<JsonElement>("/web/my/orders", Ct);

        page.GetProperty("orders").GetArrayLength().ShouldBe(1);
        page.GetProperty("missing")[0].GetProperty("section").GetString().ShouldBe("products");
    }

    [Fact]
    public async Task Without_the_read_model_there_is_a_clean_503_and_never_an_empty_history()
    {
        using var bff = ServiceHosts.Start("web-bff", services => services.ReplaceNetwork(new FakeNeighbours(_ => throw new HttpRequestException("connection refused")))).SignIn("pages.read");

        var response = await bff.Client.GetAsync("/web/my/orders", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        response.Headers.RetryAfter.ShouldNotBeNull();
    }

    private static Func<Uri, HttpResponseMessage> Shop(bool behind) => address => new(HttpStatusCode.OK)
    {
        Content = JsonContent.Create<object>(address.Host == "catalog"
            ? new[] { new { sku = "CASE", name = "Phone case" } }
            : new
            {
                behind,
                orders = new[] { new { orderId = OrderId, version = 2, status = "Confirmed", total = 250_000, placedAt = DateTimeOffset.UtcNow, lines = new[] { new { sku = "CASE", quantity = 1, unitPrice = 250_000 } } } },
            }),
    };
}
