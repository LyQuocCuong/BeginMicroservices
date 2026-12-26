using OpenFga.Sdk.Client.Model;
using ShopFlow.Access;

namespace ShopFlow.Lab17.Tests;

/// <summary>TODO 1: from facts to permissions. Straight against OpenFGA, without our services.</summary>
public sealed class T1_ModelTests(LabFixture lab)
{
    [Fact]
    public async Task The_tests_next_to_the_model_pass()
    {
        var (code, output, error) = await LabFixture.FgaAsync("model", "test", "--tests", "/model/model.tests.fga.yaml");
        code.ShouldBe(0, output + error);
    }

    [Theory]
    [InlineData("manager", "warehouse:hanoi", "can_view", true)]
    [InlineData("manager", "warehouse:hanoi", "can_cancel", true)]
    [InlineData("staff", "warehouse:hanoi", "can_view", true)]
    [InlineData("staff", "warehouse:hanoi", "can_cancel", false)]
    [InlineData("manager", "warehouse:saigon", "can_view", false)]
    [InlineData("director", "region:north", "can_cancel", true)]
    [InlineData("director", "region:vietnam", "can_cancel", true)]      // two steps up
    [InlineData("director", "region:south", "can_view", false)]
    [InlineData("member", "dealer:one", "can_view", true)]
    [InlineData("member", "dealer:one", "can_cancel", false)]
    [InlineData("admin", "dealer:one", "can_cancel", true)]
    [InlineData("admin", "dealer:two", "can_view", false)]
    public async Task An_order_from_Hanoi_for_dealer_one(string job, string place, string permission, bool allowed)
    {
        using var client = await lab.OpenAsync();
        Fact[] facts = [new("user:x", job, place), new("warehouse:hanoi", "warehouse", "order:1"), new("dealer:one", "dealer", "order:1")];
        (await client.Check(new ClientCheckRequest { User = "user:x", Relation = permission, Object = "order:1", ContextualTuples = [.. facts.Select(Tuples.From)] },
            cancellationToken: TestContext.Current.CancellationToken)).Allowed.ShouldBe(allowed);
    }
}
