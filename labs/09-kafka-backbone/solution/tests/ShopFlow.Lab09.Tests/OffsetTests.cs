using ShopFlow.Streaming;

namespace ShopFlow.Lab09.Tests;

public sealed class OffsetTests(KafkaFixture kafka) : KafkaTest(kafka)
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    [Fact]
    public async Task Lag_of_a_new_team_is_the_whole_topic()
    {
        await PublishAsync(Sample(40));

        var lag = await Offsets.LagAsync(Team, Topic);

        lag.Count.ShouldBe(4);
        lag.Sum(p => p.Lag).ShouldBe(120);
    }

    [Fact]
    public async Task Lag_is_zero_when_a_team_is_up_to_date_and_grows_again()
    {
        await PublishAsync(Sample(40));
        await ReadToTheEndAsync(Team);
        (await LagAsync(Team)).ShouldBe(0);

        await PublishAsync(Sample(10));
        (await LagAsync(Team)).ShouldBe(30);
    }

    [Fact]
    public async Task Replay_from_the_beginning_reads_everything_again()
    {
        await PublishAsync(Sample(40));
        await ReadToTheEndAsync(Team);

        await Offsets.ResetAsync(Team, Topic, from: null);

        (await ReadToTheEndAsync(Team)).Events.ShouldBe(120);
    }

    [Fact]
    public async Task Replay_from_a_moment_reads_only_what_happened_since()
    {
        var events = Sample(40, Now.AddDays(-20), Now.AddDays(-1));
        await PublishAsync(events);
        await ReadToTheEndAsync(Team);
        var from = Now.AddDays(-7);

        await Offsets.ResetAsync(Team, Topic, from);

        (await ReadToTheEndAsync(Team)).Events.ShouldBe(events.Count(e => e.OccurredAt >= from));
    }

    [Fact]
    public async Task Replay_from_a_moment_after_the_last_event_reads_nothing()
    {
        await PublishAsync(Sample(40, Now.AddDays(-20), Now.AddDays(-10)));

        await Offsets.ResetAsync(Team, Topic, Now.AddDays(-5));

        (await LagAsync(Team)).ShouldBe(0);
    }

    [Fact]
    public async Task Replay_is_refused_while_the_team_is_reading()
    {
        await PublishAsync(Sample(10));
        using var feed = NewFeed(NewStore(), Team);
        await feed.StartAsync(Ct);
        await UntilAsync(() => feed.Assigned == 4, "the consumer has joined");

        var refused = await Should.ThrowAsync<InvalidOperationException>(() => Offsets.ResetAsync(Team, Topic, from: null));
        refused.Message.ShouldContain("running consumers");

        await feed.StopAsync(Ct);
    }

    /// <summary>Starts the team with an empty store, waits until Kafka says it is done, stops it.</summary>
    private async Task<SalesReport> ReadToTheEndAsync(string group)
    {
        var store = NewStore();
        using var feed = NewFeed(store, group);
        await feed.StartAsync(Ct);
        await UntilAsync(() => LagAsync(group).GetAwaiter().GetResult() == 0, "the lag is zero");
        await feed.StopAsync(Ct);
        return store.Report();
    }
}
