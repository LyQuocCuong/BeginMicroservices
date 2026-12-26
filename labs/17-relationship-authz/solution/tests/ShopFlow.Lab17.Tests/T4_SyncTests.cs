using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using OpenFga.Sdk.Client.Model;
using ShopFlow.Access;
using ShopFlow.Staff;

namespace ShopFlow.Lab17.Tests;

/// <summary>TODO 4: the outbox arrives in OpenFGA in order, and arriving twice does no harm.</summary>
public sealed class T4_SyncTests(LabFixture lab)
{
    /// <summary>Straight to OpenFGA, past our own cache.</summary>
    private Task<bool> Can(string user, string permission = "can_cancel_orders") =>
        lab.Ordering.Services.GetRequiredService<AccessClient>().CheckAsync($"user:{user}", permission, "warehouse:hanoi", [], exact: true, TestContext.Current.CancellationToken);

    [Fact]
    public async Task What_Staff_decides_arrives()
    {
        await lab.GiveAsync("new", "manager", "warehouse:hanoi");
        (await Can("new")).ShouldBeTrue();
        await lab.TakeAsync("new", "manager", "warehouse:hanoi");
        (await Can("new")).ShouldBeFalse();
    }

    [Fact]
    public async Task Everything_twice_gives_the_same()
    {
        await lab.GiveAsync("twice", "manager", "warehouse:hanoi");
        await lab.GiveAsync("gone", "manager", "warehouse:hanoi");
        await lab.TakeAsync("gone", "manager", "warehouse:hanoi");

        await lab.ExecuteAsync("update outbox set sent_at = null");      // as if we had stopped before the commit
        await lab.SyncAsync();

        (await Can("twice")).ShouldBeTrue();
        (await Can("gone")).ShouldBeFalse();
        (await StateAsync()).Refused.ShouldBe(0);
    }

    [Fact]
    public async Task Of_several_changes_in_one_batch_the_last_one_counts()
    {
        foreach (var person in new[] { "in", "out" }) await lab.GrantAsync("quan", person, "manager", "warehouse:hanoi");
        foreach (var person in new[] { "in", "out" }) await lab.RevokeAsync(person, "manager", "warehouse:hanoi");
        await lab.GrantAsync("quan", "in", "manager", "warehouse:hanoi");
        await lab.SyncAsync();

        (await Can("in")).ShouldBeTrue();
        (await Can("out")).ShouldBeFalse();
    }

    [Fact]
    public async Task A_new_end_replaces_the_old_one()
    {
        await lab.GiveAsync("longer", "staff", "warehouse:hanoi", until: DateTimeOffset.UtcNow.AddMinutes(-1));
        (await Can("longer", "can_view_orders")).ShouldBeFalse();

        await lab.RevokeAsync("longer", "staff", "warehouse:hanoi");
        await lab.GrantAsync("quan", "longer", "staff", "warehouse:hanoi", until: DateTimeOffset.UtcNow.AddHours(1));
        await lab.SyncAsync();

        (await Can("longer", "can_view_orders")).ShouldBeTrue();
        (await StateAsync()).Refused.ShouldBe(0);
    }

    [Fact]
    public async Task One_impossible_change_does_not_hold_up_a_revocation()
    {
        await lab.GiveAsync("leaver", "manager", "warehouse:hanoi");
        await lab.ExecuteAsync("insert into outbox (action, subject, relation, object) values ('grant', 'user:x', 'boss', 'warehouse:hanoi')");     // the model knows no boss
        try
        {
            await lab.TakeAsync("leaver", "manager", "warehouse:hanoi");
            (await Can("leaver")).ShouldBeFalse();
            (await StateAsync()).Refused.ShouldBe(1);
        }
        finally { await lab.ExecuteAsync("delete from outbox where relation = 'boss'"); }
    }

    [Fact]
    public async Task Reconcile_undoes_what_was_done_by_hand()
    {
        await lab.GiveAsync("lost", "manager", "warehouse:hanoi");
        using var client = await lab.OpenAsync();
        await client.Write(new ClientWriteRequest
        {
            Writes = [Tuples.From(new("user:friend", "director", "region:vietnam"))],
            Deletes = [Tuples.KeyOf(new("user:lost", "manager", "warehouse:hanoi"))],
        }, cancellationToken: TestContext.Current.CancellationToken);
        (await Can("friend")).ShouldBeTrue();

        (await lab.Staff.As("ha").PostAsync("/sync/reconcile", null, TestContext.Current.CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        var answer = await lab.Staff.As("quan").PostAsync("/sync/reconcile", null, TestContext.Current.CancellationToken);
        var difference = (await answer.Content.ReadFromJsonAsync<Difference>(TestContext.Current.CancellationToken))!;

        difference.Removed.ShouldBe(["user:friend director region:vietnam"]);
        difference.Added.ShouldBe(["user:lost manager warehouse:hanoi"]);
        (await Can("friend")).ShouldBeFalse();
        (await Can("lost")).ShouldBeTrue();
    }

    [Theory]
    [InlineData("quan", "warehouse:hanoi", HttpStatusCode.Accepted)]
    [InlineData("phuong", "warehouse:haiphong", HttpStatusCode.Accepted)]
    [InlineData("phuong", "warehouse:saigon", HttpStatusCode.Forbidden)]
    [InlineData("ha", "warehouse:hanoi", HttpStatusCode.Forbidden)]          // not even in the own warehouse
    public async Task Who_may_give_a_job(string by, string place, HttpStatusCode expected) =>
        (await lab.GrantAsync(by, $"by-{by}", "staff", place)).ShouldBe(expected);

    private Task<SyncState> StateAsync() => lab.Staff.Services.GetRequiredService<RelationSync>().StateAsync(TestContext.Current.CancellationToken);
}
