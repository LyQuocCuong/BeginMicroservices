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
        // TODO Lab 18 (1): describe what Ordering needs from GET /products/TEA-01, and run the real CatalogClient against the mock.
        //   State: "TEA-01 is for sale". Ask only for the fields that Ordering uses, and only as strictly as Ordering needs them:
        //   which values may change tomorrow (Match.Number, Match.Integer), and which word does Ordering compare with?
        await Task.CompletedTask;
        Assert.Fail("TODO Lab 18 (1)");
    }

    [Fact]
    public async Task T1_A_product_that_is_no_longer_sold()
    {
        // TODO Lab 18 (1): state "TEA-01 is discontinued". Ordering refuses every product whose status is not ForSale. What does it need here?
        await Task.CompletedTask;
        Assert.Fail("TODO Lab 18 (1)");
    }

    [Fact]
    public async Task T1_A_product_that_does_not_exist()
    {
        // TODO Lab 18 (1): state "TEA-01 does not exist", answer 404. What does CatalogClient make of it?
        await Task.CompletedTask;
        Assert.Fail("TODO Lab 18 (1)");
    }

    private static CatalogClient Client(IConsumerContext mock) => new(new HttpClient { BaseAddress = mock.MockServerUri });
}
