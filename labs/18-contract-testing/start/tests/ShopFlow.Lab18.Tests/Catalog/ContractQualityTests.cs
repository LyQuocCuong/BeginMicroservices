using System.Text.Json;
using PactNet.Exceptions;

namespace ShopFlow.Lab18.Tests.Catalog;

/// <summary>A test of the contract itself. In real life you do this once by hand: break the provider and look whether it is found.</summary>
public sealed class ContractQualityTests
{
    /// <summary>Is the contract strict enough? A change that would break Ordering must be found.</summary>
    [Theory, InlineData("drop-unitsPerBox", "unitsPerBox"), InlineData("drop-price", "price"), InlineData("rename", "ForSale")]
    public void T2_A_change_that_breaks_Ordering_is_found(string change, string named)
    {
        var output = new Output();
        Should.Throw<PactVerificationFailedException>(() => CatalogVerification.Verify(change, output: output));
        output.ToString().ShouldContain("Failures:");
        output.ToString()[output.ToString().IndexOf("Failures:")..].ShouldContain(named);
    }

    /// <summary>Is the contract loose enough? Catalog must stay free to change what Ordering does not use.</summary>
    [Theory, InlineData("drop-barcode"), InlineData("drop-name")]
    public void T2_A_change_that_Ordering_does_not_notice_is_allowed(string change) => CatalogVerification.Verify(change);

    [Fact]
    public void T2_Every_state_in_the_contract_is_known_to_Catalog()
    {
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(Pacts.Folder, "Ordering-Catalog.json")));
        json.RootElement.GetProperty("interactions").EnumerateArray()
            .Select(i => (i.GetProperty("providerStates")[0].GetProperty("name").GetString(), i.GetProperty("response").GetProperty("status").GetInt32()))
            .ShouldBe([("TEA-01 is for sale", 200), ("TEA-01 is discontinued", 200), ("TEA-01 does not exist", 404)], ignoreOrder: true);
    }

    /// <summary>The case "discontinued" must really say something: a product that is still for sale does not pass.</summary>
    [Fact]
    public void T2_A_product_for_sale_does_not_pass_as_discontinued()
    {
        var file = Path.Combine(Directory.CreateTempSubdirectory("sf18-").FullName, "swapped.json");
        File.WriteAllText(file, File.ReadAllText(Path.Combine(Pacts.Folder, "Ordering-Catalog.json")).Replace("TEA-01 is discontinued", "TEA-01 is for sale"));
        Should.Throw<PactVerificationFailedException>(() => CatalogVerification.Verify(source: v => v.WithFileSource(new FileInfo(file))));
    }
}
