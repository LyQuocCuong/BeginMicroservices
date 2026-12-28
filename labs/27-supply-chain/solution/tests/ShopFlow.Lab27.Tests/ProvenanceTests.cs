using ShopFlow.Pipeline;

namespace ShopFlow.Lab27.Tests;

/// <summary>What the pipeline says about an image has to answer the question of the customer.</summary>
public sealed class ProvenanceTests
{
    private static readonly System.Text.Json.Nodes.JsonObject Statement = Provenance.Describe(
        new("https://git.shopflow.example/shop", "refs/heads/main", "0c1d"), "ordering", "https://ci.example/release", "run-7", new(2026, 12, 28, 22, 0, 0, TimeSpan.FromHours(7)));

    [Fact]
    public void Which_commit() => ((string?)Statement["buildDefinition"]?["resolvedDependencies"]?[0]?["digest"]?["gitCommit"]).ShouldBe("0c1d");

    [Fact]
    public void From_which_branch_of_which_repository()
    {
        var workflow = Statement["buildDefinition"]?["externalParameters"]?["workflow"];
        ((string?)workflow?["ref"]).ShouldBe("refs/heads/main", "the policy of the cluster reads this");
        ((string?)workflow?["repository"]).ShouldBe("https://git.shopflow.example/shop");
    }

    [Fact]
    public void Built_by_whom_and_when()
    {
        ((string?)Statement["runDetails"]?["builder"]?["id"]).ShouldBe("https://ci.example/release");
        ((string?)Statement["runDetails"]?["metadata"]?["invocationId"]).ShouldBe("run-7");
        ((string?)Statement["runDetails"]?["metadata"]?["finishedOn"]).ShouldBe("2026-12-28T15:00:00Z");
    }
}
