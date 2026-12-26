using PactNet.Exceptions;

namespace ShopFlow.Lab18.Tests.Pipeline;

/// <summary>The whole way with a real broker: who may go to production, and whose build stops.</summary>
public sealed class BrokerTests(BrokerFixture broker) : IClassFixture<BrokerFixture>
{
    [Fact]
    public async Task T5_A_version_that_would_break_production_is_stopped_at_the_gate()
    {
        var pair = await InProductionAsync();

        Should.Throw<PactVerificationFailedException>(() => pair.Verify("catalog-2", "drop-unitsPerBox"));
        (await pair.DeployAsync(pair.Catalog, "catalog-2")).Deployed.ShouldBeFalse();

        pair.Verify("catalog-3", "drop-barcode");
        (await pair.DeployAsync(pair.Catalog, "catalog-3")).Deployed.ShouldBeTrue();
    }

    [Fact]
    public async Task T6_A_wish_of_a_consumer_does_not_stop_the_build_of_Catalog()
    {
        var pair = await InProductionAsync();
        await pair.PublishAsync("ordering-2", body => body["weightGrams"] = 500);

        pair.Verify("catalog-2");                                                               // does not throw: Catalog broke nothing
        (await pair.DeployAsync(pair.Catalog, "catalog-2")).Deployed.ShouldBeTrue();
        var (deployed, answer) = await pair.DeployAsync(pair.Ordering, "ordering-2");           // but the wish has to wait
        deployed.ShouldBeFalse();
        answer.ShouldContain("false");                                                          // checked and failed, not just "unknown"
    }

    [Fact]
    public async Task T6_The_contract_in_production_counts_also_when_the_newest_one_asks_for_less()
    {
        var pair = await InProductionAsync();
        await pair.PublishAsync("ordering-2", body => body.Remove("unitsPerBox"));             // merged, but not deployed yet

        Should.Throw<PactVerificationFailedException>(() => pair.Verify("catalog-2", "drop-unitsPerBox"));
        (await pair.DeployAsync(pair.Catalog, "catalog-2")).Deployed.ShouldBeFalse();

        pair.Verify("catalog-1");
        (await pair.DeployAsync(pair.Ordering, "ordering-2")).Deployed.ShouldBeTrue();
        (await pair.DeployAsync(pair.Catalog, "catalog-2")).Deployed.ShouldBeTrue();            // nobody in production needs the field now
    }

    [Fact]
    public async Task Break_When_nobody_noted_the_deployment_of_Ordering_the_gate_is_open()
    {
        var pair = broker.NewPair();
        await pair.PublishAsync("ordering-1");
        pair.Verify("catalog-1");
        await broker.Pact("record-deployment", "--pacticipant", pair.Catalog, "--version", "catalog-1", "--environment", "production");
        // Ordering runs in production too, but its pipeline forgot record-deployment.

        Should.Throw<PactVerificationFailedException>(() => pair.Verify("catalog-2", "drop-unitsPerBox"));
        var asked = await broker.Pact("can-i-deploy", "--pacticipant", pair.Catalog, "--version", "catalog-2", "--to-environment", "production");
        asked.ExitCode.ShouldBe(0);
        asked.Output.ShouldContain("no missing dependencies");
    }

    /// <summary>ordering-1 and catalog-1 fit together, and both run in production.</summary>
    private async Task<BrokerFixture.Pair> InProductionAsync()
    {
        var pair = broker.NewPair();
        await pair.PublishAsync("ordering-1");
        pair.Verify("catalog-1");
        (await pair.DeployAsync(pair.Catalog, "catalog-1")).Deployed.ShouldBeTrue();
        (await pair.DeployAsync(pair.Ordering, "ordering-1")).Deployed.ShouldBeTrue();
        return pair;
    }
}
