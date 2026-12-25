using ShopFlow.Streaming;

namespace ShopFlow.Lab09.Tests;

public sealed class FeedTests(KafkaFixture kafka) : KafkaTest(kafka)
{
    [Fact]
    public async Task A_team_gets_every_event_once()
    {
        var events = Sample(100);
        await PublishAsync(events);
        var store = NewStore();
        using var feed = NewFeed(store, Team);

        await feed.StartAsync(Ct);
        await UntilAsync(() => store.Report().Events == events.Length, "all events are stored");
        await feed.StopAsync(Ct);

        var report = store.Report();
        (report.Orders, report.Repeats).ShouldBe((100, 0));
        report.RevenueByCountry.Values.Sum().ShouldBe((long)events.Where(e => e.Type == OrderEventType.OrderPaid).Sum(e => e.Amount));
    }

    [Fact]
    public async Task Two_teams_read_the_same_events_at_their_own_speed()
    {
        await PublishAsync(Sample(50));
        var (analytics, fraud) = (NewStore(), NewStore());
        using var first = NewFeed(analytics, Team);
        using var second = NewFeed(fraud, Team + "-fraud");

        await first.StartAsync(Ct);
        await UntilAsync(() => analytics.Report().Events == 150, "analytics has everything");
        fraud.Report().Events.ShouldBe(0);
        await second.StartAsync(Ct);
        await UntilAsync(() => fraud.Report().Events == 150, "fraud has everything too");

        await Task.WhenAll(first.StopAsync(Ct), second.StopAsync(Ct));
    }

    [Fact]
    public async Task A_failure_while_saving_loses_nothing()
    {
        var events = Sample(100);
        await PublishAsync(events);

        var store = await FailOnceThenRunAsync(CommitMoment.AfterSaving);

        await UntilAsync(() => store.Report().Events == events.Length, "the events of the failed batch are read again");
    }

    [Fact]
    public async Task Break_and_fix_commit_before_saving_loses_the_batch()
    {
        var events = Sample(100);
        await PublishAsync(events);

        var store = await FailOnceThenRunAsync(CommitMoment.BeforeSaving);

        // The group is done, Kafka is happy, and the events of the failed batch are nowhere.
        store.Report().Events.ShouldBeLessThan(events.Length);
    }

    /// <summary>Run 1 cannot save its first batch and dies. Run 2 is healthy and works until the lag is zero.</summary>
    private async Task<SalesStore> FailOnceThenRunAsync(CommitMoment commit)
    {
        var file = Path.Combine(Path.GetTempPath(), $"lab09-broken-{Guid.NewGuid():N}.db");
        var broken = new SalesStore(file);
        foreach (var part in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(file) + "*")) File.Delete(part);   // no tables any more
        using (var dying = NewFeed(broken, Team, o => { o.Commit = commit; o.BatchSize = 50; }))
        {
            await dying.StartAsync(Ct);
            await Should.ThrowAsync<Microsoft.Data.Sqlite.SqliteException>(() => dying.ExecuteTask!);
        }
        foreach (var part in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(file) + "*")) File.Delete(part);

        var store = NewStore();
        using var healthy = NewFeed(store, Team, o => o.Commit = commit);
        await healthy.StartAsync(Ct);
        await UntilAsync(() => LagAsync(Team).GetAwaiter().GetResult() == 0, "the lag is zero");
        await healthy.StopAsync(Ct);
        return store;
    }

    [Fact]
    public async Task A_consumer_finishes_its_batch_before_it_gives_a_partition_away()
    {
        await PublishAsync(Sample(100));
        var (first, second) = (NewStore(), NewStore());
        // Collects all 300 events and waits for more: they are read, but neither saved nor committed.
        using var waiting = NewFeed(first, Team, o => { o.BatchSize = 1_000; o.BatchWait = TimeSpan.FromMinutes(5); });
        await waiting.StartAsync(Ct);
        await UntilAsync(() => waiting.Assigned == 4 && waiting.Unsaved == 300, "the first consumer holds all events");

        using var newcomer = NewFeed(second, Team);
        await newcomer.StartAsync(Ct);
        await UntilAsync(() => newcomer.Assigned == 2 && waiting.Assigned == 2, "both have two partitions");
        await newcomer.StopAsync(Ct);
        await waiting.StopAsync(Ct);

        first.Report().Events.ShouldBe(300);
        second.Report().Events.ShouldBe(0);     // otherwise the same events were processed by two consumers
    }

    [Fact]
    public async Task More_consumers_than_partitions_leaves_some_idle()
    {
        using var stop = new CancellationTokenSource();
        var feeds = Enumerable.Range(0, 5).Select(_ => NewFeed(NewStore(), Team)).ToArray();
        foreach (var feed in feeds) await feed.StartAsync(Ct);

        await UntilAsync(() => feeds.Sum(f => f.Assigned) == 4 && feeds.Count(f => f.Assigned == 1) == 4, "four consumers have one partition each");

        feeds.Count(f => f.Assigned == 0).ShouldBe(1);
        await Task.WhenAll(feeds.Select(f => f.StopAsync(Ct)));
        foreach (var feed in feeds) feed.Dispose();
    }
}
