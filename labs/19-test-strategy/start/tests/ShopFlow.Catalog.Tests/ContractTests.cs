using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using ShopFlow.Catalog;
using ShopFlow.Testing;

namespace ShopFlow.Catalog.Tests;

/// <summary>Catalog has no neighbours and no database: its component tests need nothing but the service itself.</summary>
public sealed class ContractTests(WebApplicationFactory<CatalogApp> catalog) : IClassFixture<WebApplicationFactory<CatalogApp>>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_real_answer_still_has_everything_the_contract_promises()
    {
        var promised = Contract.Read("catalog-product.json");
        var real = await catalog.CreateClient().GetFromJsonAsync<JsonObject>($"/products/{promised["sku"]}", Ct);
        Contract.Broken(promised, real!).ShouldBeEmpty();
    }

    [Fact]
    public async Task An_unknown_product_is_a_404() =>
        (await catalog.CreateClient().GetAsync("/products/NOPE", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

    [Fact]
    public void A_field_that_got_another_name_or_another_type_breaks_the_contract()
    {
        var promised = Contract.Read("catalog-product.json");
        Contract.Broken(promised, new() { ["sku"] = "TEA-01", ["name"] = "Tea", ["price"] = 1, ["currency"] = "VND", ["color"] = "green" })
            .ShouldBe(["unitPrice: promised Number, got nothing"]);
        Contract.Broken(promised, new() { ["sku"] = "TEA-01", ["name"] = "Tea", ["unitPrice"] = "1", ["currency"] = "VND" })
            .ShouldBe(["unitPrice: promised Number, got String"]);
    }
}
