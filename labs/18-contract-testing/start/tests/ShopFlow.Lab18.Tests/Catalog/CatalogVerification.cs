using PactNet.Verifier;

namespace ShopFlow.Lab18.Tests.Catalog;

/// <summary>Does Catalog keep what its consumers rely on? Lives in the repository of Catalog.</summary>
public sealed class CatalogVerification
{
    [Fact]
    public void T2_Catalog_keeps_the_contract_with_Ordering() => Verify();

    internal static void Verify(string? change = null, Func<IPactVerifier, IPactVerifierSource>? source = null, string provider = "Catalog", Output? output = null)
    {
        using var catalog = new CatalogHost(change);
        using var verifier = new PactVerifier(provider, Pacts.Reading(output));
        verifier.WithHttpEndpoint(catalog.Url);
        (source is null ? verifier.From("Ordering-Catalog.json") : source(verifier))
            .WithProviderStateUrl(new Uri(catalog.Url, "/provider-states"))
            .Verify();
    }
}
