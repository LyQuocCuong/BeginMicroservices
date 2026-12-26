using ShopFlow.Catalog;

namespace ShopFlow.Lab13.Tests;

public sealed class T4_MoneyTests(Infrastructure infrastructure) : CatalogTest(infrastructure)
{
    private const int Dealer = 1, Stranger = 2;

    [Fact]
    public async Task A_negotiated_price_is_never_shown_to_another_customer()
    {
        var replica = await ReplicaAsync(level: 1);
        await replica.Database.SetNegotiatedPriceAsync(7, Dealer, 80_000, Ct);

        (await replica.Store.GetForCustomerAsync(7, Dealer, Ct))!.YourPrice.ShouldBe(80_000);     // the dealer comes first and fills the cache
        (await replica.Store.GetForCustomerAsync(7, Stranger, Ct))!.YourPrice.ShouldBe(107_000);
    }

    [Fact]
    public async Task The_public_page_is_still_shared_between_customers()
    {
        var replica = await ReplicaAsync(level: 1);
        for (var customer = 1; customer <= 5; customer++) await replica.Store.GetForCustomerAsync(7, customer, Ct);
        replica.PageQueries.ShouldBe(1);
    }

    [Fact]
    public async Task Checkout_charges_the_price_in_the_database_not_the_one_in_the_cache()
    {
        var replica = await ReplicaAsync(level: 1);
        await replica.PriceAsync(7);
        await replica.Database.SetPriceAsync(7, 150_000, Ct);   // nobody told the cache

        var shown = await replica.PriceAsync(7);
        shown.ShouldBe(107_000);
        var result = await replica.Checkout.PlaceAsync(new(Guid.NewGuid(), 7, 1, Stranger, shown), Ct);

        result.ShouldBe(new CheckoutResult(CheckoutOutcome.PriceChanged, 150_000));             // ask the customer, do not decide for them
        (await replica.Checkout.PlaceAsync(new(Guid.NewGuid(), 7, 1, Stranger, 150_000), Ct)).Outcome.ShouldBe(CheckoutOutcome.Placed);
    }

    [Fact]
    public async Task Checkout_knows_the_negotiated_price()
    {
        var replica = await ReplicaAsync(level: 1);
        await replica.Database.SetNegotiatedPriceAsync(7, Dealer, 80_000, Ct);
        (await replica.Checkout.PlaceAsync(new(Guid.NewGuid(), 7, 1, Dealer, 80_000), Ct)).ShouldBe(new CheckoutResult(CheckoutOutcome.Placed, 80_000));
    }
}
