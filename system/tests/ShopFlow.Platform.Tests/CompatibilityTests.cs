using System.Text.Json.Nodes;
using ShopFlow.Tests;

namespace ShopFlow.Platform.Tests;

/// <summary>What a schema registry would refuse at deployment time, refused before the merge. No container needed.</summary>
public sealed class CompatibilityTests
{
    public static TheoryData<string> Published =>
        [.. Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "published")).Select(file => Path.GetRelativePath(AppContext.BaseDirectory, file))];

    /// <summary>With EVERY published version, not only the last one: the log still has the events of all of them.</summary>
    [Theory, MemberData(nameof(Published))]
    public void The_contract_is_compatible_with_everything_that_was_published(string file) =>
        ContractCompatibility.Problems(ContractFile.Load(file), ContractFile.Load()).ShouldBeEmpty();

    [Fact]
    public void A_change_needs_a_new_version_number()
    {
        var file = Path.Combine("published", $"shopflow.asyncapi.{ContractFile.Load()["info"]!["version"]}.yaml");

        JsonNode.DeepEquals(ContractFile.Load(file), ContractFile.Load())
            .ShouldBeTrue($"{ContractFile.Current} is not what was published as {file}: raise info.version and publish a new copy");
    }

    [Theory]
    [InlineData("total: { type: number, minimum: 0 }", "total: { type: object }", "type changed")]                                  // the mistake of Lab 10
    [InlineData("changedAt: { type: string, format: date-time }", "changed: { type: string, format: date-time }", "removed")]       // renamed
    [InlineData("changedAt, customerId, status, placedAt", "changedAt, customerId, placedAt", "not required any more")]
    [InlineData("        currency: { type: string, pattern: '^[A-Z]{3}$' }", "        currency: { type: string }", "pattern changed")]
    [InlineData("name: com.shopflow.ordering.order-changed.v1", "name: com.shopflow.ordering.order-changed.v2", "removed")]
    [InlineData("address: orders.v1", "address: orders.v2", "moved")]
    public void A_breaking_change_is_refused(string old, string changed, string problem) =>
        ContractCompatibility.Problems(ContractFile.Load(), Changed(old, changed)).ShouldContain(p => p.Contains(problem));

    [Fact]
    public void A_new_required_field_is_refused_and_a_new_optional_one_is_welcome()
    {
        const string Version = "        version: { type: integer";
        const string Channel = "        channel: { type: string }\n";

        ContractCompatibility.Problems(ContractFile.Load(), Changed(Version, Channel + Version)).ShouldBeEmpty();

        var required = ContractFile.Parse(Text().Replace(Version, Channel + Version).Replace("[orderId, version, changedAt", "[orderId, version, channel, changedAt"));
        ContractCompatibility.Problems(ContractFile.Load(), required).ShouldHaveSingleItem().ShouldContain("channel: new and required");
    }

    private static string Text() => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, ContractFile.Current)).ReplaceLineEndings("\n");

    private static JsonObject Changed(string old, string changed)
    {
        Text().ShouldContain(old);
        return ContractFile.Parse(Text().Replace(old, changed));
    }
}
