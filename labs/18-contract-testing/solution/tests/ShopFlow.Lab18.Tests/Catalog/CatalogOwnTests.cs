using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace ShopFlow.Lab18.Tests.Catalog;

/// <summary>The tests that the team of Catalog had. They know nothing about who reads the answer.</summary>
public sealed class CatalogOwnTests
{
    [Fact]
    public async Task A_product_can_be_read()
    {
        using var catalog = new CatalogHost();
        var product = await catalog.CreateClient().GetFromJsonAsync<JsonElement>("/products/TEA-01", TestContext.Current.CancellationToken);
        product.GetProperty("sku").GetString().ShouldBe("TEA-01");
        product.GetProperty("name").GetString().ShouldBe("Oolong tea 500 g");
    }

    [Fact]
    public async Task An_unknown_product_is_a_404()
    {
        using var catalog = new CatalogHost();
        (await catalog.CreateClient().GetAsync("/products/NOPE", TestContext.Current.CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
