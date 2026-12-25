using System.Net;
using System.Net.Http.Json;
using ShopFlow.Ordering;

namespace ShopFlow.Lab08.Tests;

public sealed class PriceRuleTests
{
    private static readonly Price Copy = new("SKU-001", 10, 1), Current = new("SKU-001", 12, 2);
    private static Task<Price?> CatalogAnswers() => Task.FromResult<Price?>(Current);
    private static Task<Price?> CatalogIsDown() => throw new HttpRequestException("connection refused");

    [Theory, InlineData(0), InlineData(5)]
    public async Task A_fresh_copy_is_used_without_asking(int minutes) =>
        (await PriceRule.ChooseAsync(Copy, TimeSpan.FromMinutes(minutes), () => throw new ShouldAssertException("asked Catalog"))).ShouldBe(Copy);

    [Theory, InlineData(6), InlineData(600)]
    public async Task A_stale_copy_is_replaced_by_what_Catalog_says(int minutes) =>
        (await PriceRule.ChooseAsync(Copy, TimeSpan.FromMinutes(minutes), CatalogAnswers)).ShouldBe(Current);

    [Theory, InlineData(6), InlineData(60)]
    public async Task Catalog_down_and_a_stale_copy_we_still_sell(int minutes) =>
        (await PriceRule.ChooseAsync(Copy, TimeSpan.FromMinutes(minutes), CatalogIsDown)).ShouldBe(Copy);

    [Fact]
    public async Task Catalog_down_and_a_copy_too_old_we_refuse() =>
        await Should.ThrowAsync<HttpRequestException>(() => PriceRule.ChooseAsync(Copy, TimeSpan.FromMinutes(61), CatalogIsDown));

    [Fact]
    public async Task A_product_we_have_no_copy_of_is_asked_for()
    {
        (await PriceRule.ChooseAsync(null, TimeSpan.Zero, CatalogAnswers)).ShouldBe(Current);
        await Should.ThrowAsync<HttpRequestException>(() => PriceRule.ChooseAsync(null, TimeSpan.Zero, CatalogIsDown));
    }
}

public sealed class PriceCopyTests(Containers containers) : ShopTest(containers)
{
    [Fact]
    public async Task A_price_change_reaches_the_copy_as_an_event()
    {
        await ChangePriceAsync(99);
        await EventuallyAsync(async () => (await CopyAsync()).ShouldBe(new Price("SKU-001", 99, 2)));
    }

    [Fact]
    public async Task An_older_price_that_arrives_late_changes_nothing()
    {
        var copy = From<PriceCopy>("ordering");

        await copy.ApplyAsync(new Price("SKU-001", 30, 3));
        await copy.ApplyAsync(new Price("SKU-001", 20, 2));   // overtaken on the way

        (await CopyAsync()).ShouldBe(new Price("SKU-001", 30, 3));
    }

    [Fact]
    public async Task While_the_feed_is_alive_a_checkout_does_not_need_Catalog()
    {
        await StopAsync("catalog");
        var order = Request();

        (await CheckoutAsync(order)).ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task When_the_feed_is_silent_too_long_Ordering_asks_and_finally_refuses()
    {
        Clock.Offset = TimeSpan.FromMinutes(30);
        await StopAsync("catalog");
        var order = Request();
        (await CheckoutAsync(order)).ShouldBe(HttpStatusCode.Created);     // stale but usable, and the order says so
        (await From<OrderStore>("ordering").FindAsync(order.OrderId, Ct))!.PricesAsOf.ShouldBeLessThan(Clock.GetUtcNow().AddMinutes(-29));

        Clock.Offset = TimeSpan.FromMinutes(61);
        (await CheckoutAsync(Request())).ShouldBe(HttpStatusCode.ServiceUnavailable);

        await From<PriceCopy>("ordering").HeardAsync(Clock.GetUtcNow());   // a heartbeat: nothing changed, the copy is good again
        (await CheckoutAsync(Request())).ShouldBe(HttpStatusCode.Created);
    }

    private async Task<Price?> CopyAsync() => (await From<PriceCopy>("ordering").ReadAsync(["SKU-001"], Ct)).Prices.GetValueOrDefault("SKU-001");
    private async Task ChangePriceAsync(decimal amount) =>
        (await Http.PutAsJsonAsync(Url("catalog", "/prices/SKU-001"), new { amount }, Ct)).EnsureSuccessStatusCode();
}
