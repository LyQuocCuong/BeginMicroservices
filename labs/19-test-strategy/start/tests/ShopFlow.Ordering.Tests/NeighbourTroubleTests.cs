using System.Diagnostics;
using System.Net;

namespace ShopFlow.Ordering.Tests;

/// <summary>What nobody can order from a real neighbour: an error, silence, or half an answer, exactly now and exactly once.</summary>
public sealed class NeighbourTroubleTests(SharedInfrastructure shared) : IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private OrderingHost ordering = null!;

    public async ValueTask InitializeAsync() => ordering = await OrderingHost.StartAsync(shared);
    public ValueTask DisposeAsync() => ordering.DisposeAsync();

    [Theory]
    [InlineData("error")]
    [InlineData("hangs up")]
    [InlineData("silence")]
    [InlineData("half an answer")]
    public async Task One_trouble_is_repaired_by_asking_again(string trouble)
    {
        _ = trouble switch
        {
            "error" => ordering.Catalog.Fails(),
            "hangs up" => ordering.Catalog.HangsUp(),
            "silence" => ordering.Catalog.NeverAnswers(),
            _ => ordering.Catalog.BreaksOffHalfway()
        };
        (await ordering.PlacedAsync(Ct)).Total.ShouldBe(185_000);
        ordering.Catalog.Calls.ShouldBe(2);
    }

    [Fact]
    public async Task A_Catalog_that_stays_broken_gives_a_clear_answer_and_no_order()
    {
        ordering.Catalog.Fails(times: 50, status: 503);
        (await ordering.PlaceAsync(Ct)).StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        ordering.Catalog.Calls.ShouldBe(3);
        (await ordering.Http.GetStringAsync("/customers/C-1042/orders", Ct)).ShouldBe("[]");
    }

    [Fact]
    public async Task A_Catalog_that_says_nothing_does_not_keep_the_customer_waiting()
    {
        ordering.Catalog.NeverAnswers(times: 50);
        var watch = Stopwatch.StartNew();
        (await ordering.PlaceAsync(Ct)).StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        // The rule is 2 seconds. The test allows 10: it has to tell "a limit" from "no limit" (100 s), also on a busy build server.
        watch.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(10));
    }

    [Theory]
    [InlineData("""{"sku":"TEA-01","name":"Oolong tea 500 g","price":185000,"currency":"VND"}""")]
    [InlineData("""<html>We are back soon</html>""")]
    public async Task An_answer_without_a_price_is_not_a_price_of_zero(string answer)
    {
        ordering.Catalog.Says(answer);
        (await ordering.PlaceAsync(Ct)).StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
    }

    [Fact]
    public async Task An_unknown_product_is_an_answer_and_not_a_trouble()
    {
        (await ordering.PlaceAsync(Ct, "NOPE")).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        ordering.Catalog.Calls.ShouldBe(1);
    }
}
