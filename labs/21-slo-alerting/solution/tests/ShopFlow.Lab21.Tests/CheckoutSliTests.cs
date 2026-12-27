using System.Net;
using ShopFlow.Ordering;

namespace ShopFlow.Lab21.Tests;

[Collection(OrderingHost.OneAtATime)]
public sealed class CheckoutSliTests(Database databases)
{
    [Theory]
    [InlineData(202, 0.2, true, "all is well")]
    [InlineData(400, 0.2, true, "a good answer to a bad question")]
    [InlineData(409, 0.2, true, "sold out is an answer")]
    [InlineData(500, 0.2, false, "we broke it")]
    [InlineData(503, 0.0, false, "a fast error is still an error")]
    [InlineData(429, 0.0, false, "we were too small, the customer did nothing wrong")]
    [InlineData(202, 1.5, false, "too late is no better than not at all")]
    [InlineData(499, 0.2, true, "changed their mind")]
    [InlineData(499, 9.0, false, "had enough of waiting")]
    public void Good_is_what_the_customer_calls_good(int status, double seconds, bool good, string because) =>
        CheckoutSli.IsGood(status, TimeSpan.FromSeconds(seconds)).ShouldBe(good, because);

    [Fact]
    public async Task Every_series_is_there_with_a_zero_before_the_first_customer()
    {
        await using var host = new OrderingHost(await databases.NewAsync());
        _ = host.Services;
        foreach (var slo in new[] { "checkout", "confirmation" })
            foreach (var result in new[] { "good", "bad" }) host.Sent(slo, result).ShouldBe(0, $"{slo}/{result}");
    }

    [Fact]
    public async Task Each_checkout_counts_once_and_only_checkouts_count()
    {
        await using var host = new OrderingHost(await databases.NewAsync());
        (await host.CheckoutAsync()).ShouldBe(HttpStatusCode.Accepted);
        (await host.CheckoutAsync(sku: "")).ShouldBe(HttpStatusCode.BadRequest);
        host.Faults.Now = new(FailPercent: 100);
        (await host.CheckoutAsync()).ShouldBe(HttpStatusCode.InternalServerError);
        await host.CreateClient().GetAsync("/health", TestContext.Current.CancellationToken);

        host.Sent("checkout", "good").ShouldBe(2);
        host.Sent("checkout", "bad").ShouldBe(1);
    }
}
