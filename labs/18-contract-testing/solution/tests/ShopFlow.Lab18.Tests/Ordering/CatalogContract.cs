using System.Net;
using PactNet;
using PactNet.Matchers;
using ShopFlow.Ordering;

namespace ShopFlow.Lab18.Tests.Ordering;

/// <summary>What Ordering needs from Catalog. Lives in the repository of Ordering, and runs the real CatalogClient.</summary>
public sealed class CatalogContract : IClassFixture<CatalogContract.NewFile>
{
    public sealed class NewFile { public NewFile() => Pacts.StartAgain("Ordering-Catalog.json"); }

    private readonly IPactBuilderV4 pact = Pact.V4("Ordering", "Catalog", Pacts.Writing()).WithHttpInteractions();

    [Fact]
    public async Task T1_A_product_that_is_for_sale()
    {
        pact.UponReceiving("a request for a product")
            .Given("TEA-01 is for sale")
            .WithRequest(HttpMethod.Get, "/products/TEA-01")
            .WillRespond()
            .WithStatus(HttpStatusCode.OK)
            .WithJsonBody(new
            {
                sku = "TEA-01",                      // we asked for it, so it must be this one
                price = Match.Number(185_000),       // any number: Catalog may change its prices
                unitsPerBox = Match.Integer(12),
                status = "ForSale"                   // Ordering compares with this word, so the word is part of the contract
            });

        await pact.VerifyAsync(async mock =>
            (await Client(mock).FindAsync("TEA-01")).ShouldBe(new ProductInfo("TEA-01", 185_000, 12, "ForSale")));
    }

    [Fact]
    public async Task T1_A_product_that_is_no_longer_sold()
    {
        pact.UponReceiving("a request for a product")
            .Given("TEA-01 is discontinued")
            .WithRequest(HttpMethod.Get, "/products/TEA-01")
            .WillRespond()
            .WithStatus(HttpStatusCode.OK)
            .WithJsonBody(new { status = Match.Regex("Discontinued", "^(?!ForSale$).+") });   // any word but ForSale; the rest is not used here

        await pact.VerifyAsync(async mock => (await Client(mock).FindAsync("TEA-01"))!.Status.ShouldBe("Discontinued"));
    }

    [Fact]
    public async Task T1_A_product_that_does_not_exist()
    {
        pact.UponReceiving("a request for a product")
            .Given("TEA-01 does not exist")
            .WithRequest(HttpMethod.Get, "/products/TEA-01")
            .WillRespond()
            .WithStatus(HttpStatusCode.NotFound);

        await pact.VerifyAsync(async mock => (await Client(mock).FindAsync("TEA-01")).ShouldBeNull());
    }

    private static CatalogClient Client(IConsumerContext mock) => new(new HttpClient { BaseAddress = mock.MockServerUri });
}
