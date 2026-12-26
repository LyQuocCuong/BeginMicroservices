using System.Net;
using System.Text;
using ShopFlow.Ordering;

namespace ShopFlow.Lab18.Tests.Ordering;

/// <summary>The tests that the team of Ordering had. Catalog is a text that somebody copied last year, and nobody checks that it is still true.</summary>
public sealed class OrderingOwnTests
{
    private const string LastYear = """{ "sku": "TEA-01", "name": "Oolong tea 500 g", "barcode": "8931234500017", "price": 185000, "unitsPerBox": 12, "status": "ForSale" }""";

    [Theory, InlineData(12, 1), InlineData(13, 2), InlineData(30, 3)]
    public async Task The_customer_pays_for_the_boxes(int quantity, int boxes)
    {
        var (order, _) = await Book(LastYear).PlaceAsync(new("lan", "TEA-01", quantity), TestContext.Current.CancellationToken);
        order!.Total.ShouldBe(185_000 * quantity + 15_000 * boxes);
    }

    [Fact]
    public async Task A_discontinued_product_is_refused() =>
        (await Book(LastYear.Replace("ForSale", "Discontinued")).PlaceAsync(new("lan", "TEA-01", 1), TestContext.Current.CancellationToken)).Refused.ShouldNotBeNull();

    private static OrderBook Book(string answer) =>
        new(new CatalogClient(new HttpClient(new Stub(answer)) { BaseAddress = new Uri("http://catalog") }), new OrderEvents(), TimeProvider.System);

    private sealed class Stub(string answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer, Encoding.UTF8, "application/json") });
    }
}
