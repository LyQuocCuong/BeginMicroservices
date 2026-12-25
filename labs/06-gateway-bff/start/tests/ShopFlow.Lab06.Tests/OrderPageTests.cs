using System.Diagnostics;
using System.Net;
using System.Text.Json;
using ShopFlow.Services;

namespace ShopFlow.Lab06.Tests;

/// <summary>The BFF: one call for the whole page, and a page with a hole instead of no page.</summary>
public sealed class OrderPageTests : IAsyncLifetime
{
    private LocalShop _shop = null!;

    public async ValueTask InitializeAsync() => _shop = await LocalShop.StartAsync();
    public ValueTask DisposeAsync() => _shop.DisposeAsync();

    [Fact]
    public async Task The_page_combines_three_services_in_one_answer()
    {
        var page = await _shop.GetJsonAsync($"{_shop.Bff}/web/orders/1");

        page.GetProperty("lines")[0].GetProperty("name").GetString().ShouldStartWith("Product ");
        page.GetProperty("shipment").GetProperty("trackingCode").GetString().ShouldBe("FS000001");
        page.GetProperty("isComplete").GetBoolean().ShouldBeTrue();
        Missing(page).ShouldBeEmpty();
    }

    [Fact]
    public async Task Shipping_down_the_page_still_comes_and_says_what_is_missing()
    {
        await _shop.BreakAsync(_shop.Shipping, ChaosMode.Fail);

        using var response = await _shop.GetAsync($"{_shop.Bff}/web/orders/1");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.CacheControl!.NoStore.ShouldBeTrue();
        var page = JsonDocument.Parse(await response.Content.ReadAsStringAsync(LocalShop.Ct)).RootElement;
        Missing(page).ShouldBe(["shipment: error"]);
        page.GetProperty("isComplete").GetBoolean().ShouldBeFalse();
        page.GetProperty("lines")[0].GetProperty("name").GetString().ShouldStartWith("Product ");
    }

    [Fact]
    public async Task Catalog_down_the_lines_keep_their_sku_and_price()
    {
        await _shop.BreakAsync(_shop.Catalog, ChaosMode.Fail);

        var page = await _shop.GetJsonAsync($"{_shop.Bff}/web/orders/1");

        Missing(page).ShouldBe(["products: error"]);
        var line = page.GetProperty("lines")[0];
        line.GetProperty("sku").GetString().ShouldBe("SKU-008");
        line.GetProperty("unitPrice").GetDecimal().ShouldBe(150_000m);
        line.GetProperty("name").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task A_slow_service_costs_the_page_its_deadline_not_the_full_wait()
    {
        await using var shop = await LocalShop.StartAsync(sectionMs: 1000);
        (await shop.GetJsonAsync($"{shop.Bff}/web/orders/1")).GetProperty("id").GetInt32().ShouldBe(1);   // warm up
        await shop.BreakAsync(shop.Shipping, ChaosMode.Slow);

        var clock = Stopwatch.StartNew();
        var page = await shop.GetJsonAsync($"{shop.Bff}/web/orders/1");

        Missing(page).ShouldBe(["shipment: timeout"]);
        clock.Elapsed.ShouldBeLessThan(Chaos.SlowBy);
    }

    [Fact]
    public async Task Not_shipped_yet_is_an_answer_not_a_missing_section()
    {
        var page = await _shop.GetJsonAsync($"{_shop.Bff}/web/orders/4");

        page.GetProperty("shipment").ValueKind.ShouldBe(JsonValueKind.Null);
        page.GetProperty("isComplete").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task Without_the_order_there_is_no_page()
    {
        (await _shop.GetAsync($"{_shop.Bff}/web/orders/5000")).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        await _shop.BreakAsync(_shop.Ordering, ChaosMode.Fail);

        (await _shop.GetAsync($"{_shop.Bff}/web/orders/1")).StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
    }

    private static string[] Missing(JsonElement page) => page.TryGetProperty("missing", out var missing)
        ? [.. missing.EnumerateArray().Select(m => $"{m.GetProperty("section")}: {m.GetProperty("reason")}")]
        : ["the page does not say what is missing"];
}
