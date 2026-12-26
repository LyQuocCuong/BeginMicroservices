using System.Net;
using System.Text.Json;
using PactNet;
using PactNet.Exceptions;
using PactNet.Matchers;
using ShopFlow.Lab18.Tests.Catalog;
using ShopFlow.Ordering;

namespace ShopFlow.Lab18.Tests;

/// <summary>The Break and Fix part of the README.</summary>
public sealed class BreakTests
{
    [Fact]
    public async Task A_contract_with_exact_values_fails_when_only_the_data_is_different()
    {
        var output = new Output();
        var exact = await ContractAsync(price: 185_000m);
        Should.Throw<PactVerificationFailedException>(() => CatalogVerification.Verify(source: v => v.WithFileSource(exact), output: output));
        output.ToString().ShouldContain("$.price");

        var byType = await ContractAsync(price: Match.Number(185_000));
        CatalogVerification.Verify(source: v => v.WithFileSource(byType));
    }

    [Fact]
    public void A_contract_does_not_see_that_a_price_means_something_else() => CatalogVerification.Verify("thousands");

    [Fact]
    public void A_missing_field_becomes_zero_unless_you_ask_for_an_error()
    {
        const string answer = """{ "sku": "TEA-01", "price": 185000, "status": "ForSale" }""";
        JsonSerializer.Deserialize<ProductInfo>(answer, JsonSerializerOptions.Web)!.UnitsPerBox.ShouldBe(0);

        var strict = new JsonSerializerOptions(JsonSerializerDefaults.Web) { RespectRequiredConstructorParameters = true };
        Should.Throw<JsonException>(() => JsonSerializer.Deserialize<ProductInfo>(answer, strict)).Message.ShouldContain("unitsPerBox");
    }

    private static async Task<FileInfo> ContractAsync(object price)
    {
        var folder = Directory.CreateTempSubdirectory("sf18-").FullName;
        var pact = Pact.V4("Ordering", "Catalog", Pacts.Writing(folder)).WithHttpInteractions();
        pact.UponReceiving("a request for a product").Given("TEA-01 is for sale")
            .WithRequest(HttpMethod.Get, "/products/TEA-01").WillRespond().WithStatus(HttpStatusCode.OK).WithJsonBody(new { price });
        await pact.VerifyAsync(async mock =>
            (await new CatalogClient(new HttpClient { BaseAddress = mock.MockServerUri }).FindAsync("TEA-01"))!.Price.ShouldBe(185_000));
        return new FileInfo(Path.Combine(folder, "Ordering-Catalog.json"));
    }
}
