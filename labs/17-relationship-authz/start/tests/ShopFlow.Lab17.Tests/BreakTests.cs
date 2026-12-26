using OpenFga.Sdk.Client.Model;
using OpenFga.Sdk.Exceptions;
using ShopFlow.Access;

namespace ShopFlow.Lab17.Tests;

/// <summary>What OpenFGA itself does. These are green from the start: they show the traps, not our code.</summary>
public sealed class BreakTests(LabFixture lab)
{
    [Fact]
    public async Task A_list_of_orders_is_cut_off_at_1000_without_a_word()
    {
        using var client = await lab.PublishAsync(lab.ApiUrl, "cut-off");
        await client.Write(new ClientWriteRequest { Writes = [Tuples.From(new("dealer:d", "dealer", "order:0")), Tuples.From(new("user:x", "member", "dealer:d"))] }, cancellationToken: TestContext.Current.CancellationToken);
        await Parallel.ForEachAsync(Enumerable.Range(1, 1200).Chunk(100), TestContext.Current.CancellationToken, async (some, ct) =>
            await client.Write(new ClientWriteRequest { Writes = [.. some.Select(i => Tuples.From(new("user:x", "staff", $"warehouse:w{i}")))] }, cancellationToken: ct));

        var list = await client.ListObjects(new ClientListObjectsRequest { User = "user:x", Relation = "staff", Type = "warehouse", Context = new { now = DateTime.UtcNow } }, cancellationToken: TestContext.Current.CancellationToken);
        list.Objects.Count.ShouldBe(1000);      // 1,200 would be right, and nothing in the answer says so
    }

    [Fact]
    public async Task Forgetting_the_time_is_an_error_and_not_a_no()
    {
        using var client = await lab.PublishAsync(lab.ApiUrl, "no-time");
        await client.Write(new ClientWriteRequest { Writes = [Tuples.From(new("user:x", "staff", "warehouse:hanoi", DateTimeOffset.UtcNow.AddHours(1)))] }, cancellationToken: TestContext.Current.CancellationToken);
        var error = await Should.ThrowAsync<FgaApiValidationError>(() => client.Check(new ClientCheckRequest { User = "user:x", Relation = "staff", Object = "warehouse:hanoi" }, cancellationToken: TestContext.Current.CancellationToken));
        error.Message.ShouldContain("now");
    }
}
