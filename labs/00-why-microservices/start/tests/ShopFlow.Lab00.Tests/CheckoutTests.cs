using System.Net;
using System.Net.Http.Json;
using ShopFlow.Shop;

namespace ShopFlow.Lab00.Tests;

public sealed class CheckoutTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("monolith")]
    [InlineData("services")]
    public async Task Both_architectures_place_the_same_order(string architecture)
    {
        using var shop = Shop.Create(architecture);

        var response = await shop.Checkout.PostAsJsonAsync("/checkout", new CheckoutRequest("PHONE", 2), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<CheckoutResult>(Ct))!.Total.ShouldBe(40_000_000m);
        (await AvailableAsync(shop, "PHONE")).ShouldBe(8);
    }

    [Theory]
    [InlineData("monolith")]
    [InlineData("services")]
    public async Task A_business_no_stays_a_business_no(string architecture)
    {
        using var shop = Shop.Create(architecture);

        (await PlaceAsync(shop, "UNICORN", 1)).ShouldBe(HttpStatusCode.NotFound);
        (await PlaceAsync(shop, "PHONE", 11)).ShouldBe(HttpStatusCode.Conflict);
    }

    [Theory]
    [InlineData("monolith")]
    [InlineData("services")]
    public async Task A_declined_payment_gives_the_stock_back(string architecture)
    {
        using var shop = Shop.Create(architecture);

        (await PlaceAsync(shop, "YACHT", 1)).ShouldBe(HttpStatusCode.PaymentRequired);

        (await AvailableAsync(shop, "YACHT")).ShouldBe(10);
    }

    [Fact]
    public async Task When_the_payment_service_is_down_the_customer_gets_503_and_the_stock_is_given_back()
    {
        using var shop = Shop.Services(payment: new DownHandler());

        (await PlaceAsync(shop, "PHONE", 2)).ShouldBe(HttpStatusCode.ServiceUnavailable);

        (await AvailableAsync(shop, "PHONE")).ShouldBe(10);
    }

    /// <summary>
    /// Not a bug of this lab but its lesson: the undo is a network call too, and it can fail. The stock stays taken for
    /// an order that does not exist. A monolith with one transaction cannot get into this state. Outbox, saga and
    /// Temporal (Lab 11, 15) exist because of this test.
    /// </summary>
    [Fact]
    public async Task When_the_undo_fails_too_stock_is_lost_without_an_order()
    {
        // Inventory answers the reservation and dies before the release.
        using var shop = Shop.Services(payment: new DownHandler(), inventory: inner => new DiesAfter(1, inner));

        (await PlaceAsync(shop, "PHONE", 2)).ShouldBe(HttpStatusCode.ServiceUnavailable);

        (await AvailableAsync(shop, "PHONE")).ShouldBe(8);
    }

    private static async Task<HttpStatusCode> PlaceAsync(Shop shop, string sku, int quantity) =>
        (await shop.Checkout.PostAsJsonAsync("/checkout", new CheckoutRequest(sku, quantity), Ct)).StatusCode;

    private static async Task<int> AvailableAsync(Shop shop, string sku) =>
        (await shop.Inventory.GetFromJsonAsync<StockReply>($"/stock/{sku}", Ct))!.Available;
}
