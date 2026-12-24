using ShopFlow.Coupling;

namespace ShopFlow.Lab01.Tests;

public sealed class ChattyTests
{
    private static readonly Cart Cart = new([new("PHONE", 1), new("CASE", 2), new("CABLE", 1)], "VIP-7", "WELCOME", "HCM");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Split_too_fine_one_total_costs_seven_calls_and_a_coarse_API_costs_one()
    {
        await using var service = await PricingService.StartAsync("http://127.0.0.1:0", DayOfWeek.Friday);
        using var http = new HttpClient { BaseAddress = service.Address };
        var expected = PricingRules.Quote(Cart, DayOfWeek.Friday);

        (await new ChattyPricing(http).QuoteAsync(Cart, Ct)).ShouldBe(expected);
        service.Requests.ShouldBe(7);

        (await new CoarsePricing(http).QuoteAsync(Cart, Ct)).ShouldBe(expected);
        service.Requests.ShouldBe(8);

        (await new LocalPricing(DayOfWeek.Friday).QuoteAsync(Cart, Ct)).ShouldBe(expected);
        service.Requests.ShouldBe(8);
    }

    [Fact]
    public void A_request_needs_every_service_it_calls_plus_the_one_that_receives_it()
    {
        var cost = CallCost.Of(new UseCase("checkout", [new Call("Pricing", 7), new Call("Payment", 1)]), 0.999, roundTripMs: 2);

        cost.RoundTrips.ShouldBe(8);
        cost.Services.ShouldBe(3);
        cost.Availability.ShouldBe(0.997003, tolerance: 0.000001);
        cost.NetworkMs.ShouldBe(16);
    }
}
