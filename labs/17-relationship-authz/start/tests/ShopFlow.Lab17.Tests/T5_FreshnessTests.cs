using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using OpenFga.Sdk.Client.Model;
using ShopFlow.Access;
using ShopFlow.Ordering;

namespace ShopFlow.Lab17.Tests;

/// <summary>TODO 5: looking may use an answer from a few seconds ago. Changing something may not.</summary>
public sealed class T5_FreshnessTests(LabFixture lab)
{
    [Fact]
    public async Task After_a_revocation_looking_ends_within_ten_seconds_and_cancelling_at_once()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var ordering = lab.Start<OrderBook>("ordering", clock);
        await lab.GiveAsync("leaving", "manager", "warehouse:hanoi");
        (await ordering.SeeAsync("leaving", 40)).ShouldBe(HttpStatusCode.OK);
        (await ordering.ListAsync("leaving")).ShouldNotBeEmpty();

        await lab.TakeAsync("leaving", "manager", "warehouse:hanoi");

        (await ordering.CancelAsync("leaving", 40)).ShouldBe(HttpStatusCode.NotFound);
        clock.Advance(TimeSpan.FromSeconds(9.9));
        (await ordering.SeeAsync("leaving", 40)).ShouldBe(HttpStatusCode.OK);         // the price of the cache, and we know how high it is
        clock.Advance(TimeSpan.FromSeconds(0.2));
        (await ordering.SeeAsync("leaving", 40)).ShouldBe(HttpStatusCode.NotFound);
        (await ordering.ListAsync("leaving")).ShouldBeEmpty();
    }

    [Fact]
    public async Task The_same_question_is_asked_once()
    {
        var line = new Line();
        var ordering = lab.Start<OrderBook>("ordering", new FakeTimeProvider(DateTimeOffset.UtcNow), line);
        await ordering.SeeAsync("ha", Requests.Hanoi);
        var asked = line.Questions;
        for (var i = 0; i < 10; i++) (await ordering.SeeAsync("ha", Requests.Hanoi)).ShouldBe(HttpStatusCode.OK);
        line.Questions.ShouldBe(asked);
    }

    [Fact]
    public async Task The_answer_for_one_is_not_the_answer_for_another()
    {
        var decisions = lab.Ordering.Services.GetRequiredService<Decisions>();
        (await MinhAsync("can_view", "warehouse:hanoi")).ShouldBeTrue();
        (await MinhAsync("can_cancel", "warehouse:hanoi")).ShouldBeFalse();     // another permission
        (await MinhAsync("can_view", "warehouse:saigon")).ShouldBeFalse();      // the same order after it has moved to another warehouse
        Task<bool> MinhAsync(string permission, string warehouse) =>
            decisions.CanAsync("user:minh", permission, "order:2", Freshness.Recent, TestContext.Current.CancellationToken, new Fact(warehouse, "warehouse", "order:2"));

        (await lab.Ordering.SeeAsync("quan", 50)).ShouldBe(HttpStatusCode.OK);
        (await lab.Ordering.SeeAsync("son", 50)).ShouldBe(HttpStatusCode.NotFound);
        (await lab.Ordering.SeeAsync("quan", 53)).ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Now_goes_past_the_cache_inside_OpenFGA_too()
    {
        using var client = await lab.PublishAsync(lab.CachingApiUrl, "shopflow");            // this server remembers its answers for five minutes
        var ha = Tuples.From(new("user:ha", "manager", "warehouse:hanoi"));
        await client.Write(new ClientWriteRequest { Writes = [ha] }, cancellationToken: TestContext.Current.CancellationToken);
        var decisions = lab.Start<OrderBook>("ordering", new FakeTimeProvider(DateTimeOffset.UtcNow), apiUrl: lab.CachingApiUrl).Services.GetRequiredService<Decisions>();
        (await AskAsync(Freshness.Recent, "order:1")).ShouldBeTrue();

        await client.Write(new ClientWriteRequest { Deletes = [new() { User = ha.User, Relation = ha.Relation, Object = ha.Object }] }, cancellationToken: TestContext.Current.CancellationToken);

        (await AskAsync(Freshness.Now, "order:1")).ShouldBeFalse();     // the clock of this test stands still: another "now" would be another question to that cache

        Task<bool> AskAsync(Freshness freshness, string order) =>
            decisions.CanAsync("user:ha", "can_cancel", order, freshness, TestContext.Current.CancellationToken, new Fact("warehouse:hanoi", "warehouse", order));
    }
}
