using System.Diagnostics;
using Confluent.Kafka;
using Confluent.Kafka.Admin;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Driver;
using ShopFlow.ReadModels;

namespace ShopFlow.Drill;

public static class Drills
{
    public static async Task SeedAsync(ReadModelSet models, int orders)
    {
        using var admin = models.KafkaAdmin();
        if (!await OrdersTopic.CreateAsync(admin, models.Options.Topic)) { Console.WriteLine($"{models.Options.Topic} exists already. Start over with: docker compose down -v"); return; }
        var clock = Stopwatch.StartNew();
        var events = await EventsAsync(models, SampleOrders.Create(orders));
        using var publisher = new OrderPublisher(models.Options.BootstrapServers, models.Options.Topic);
        Console.WriteLine($"{publisher.PublishAll(events.OrderBy(e => e.OccurredAt)):N0} events of {orders:N0} orders in {models.Options.Topic}, {clock.Elapsed.TotalSeconds:F1} s");
    }

    public static async Task StatusAsync(ReadModelSet models)
    {
        using var admin = models.KafkaAdmin();
        Console.WriteLine($"live: {await models.Switch.LiveAsync() ?? "none"}");
        foreach (var generation in await models.GenerationsAsync())
        {
            var store = models.Store(generation);
            var lag = await models.LagAsync(admin, generation);
            Console.WriteLine($"{generation}: {await store.Orders.CountDocumentsAsync(FilterDefinition<OrderView>.Empty),9:N0} orders   lag {lag,9:N0}   orders with a gap {(await store.GapsAsync()).Count}");
        }
    }

    /// <summary>
    /// The relay of Ordering failed to send some OrderPaid events and sent them again later, after OrderShipped. Other events were sent twice.
    /// One event is lost for good. Every 20th, every 10th and the last order: the same ones in each run.
    /// </summary>
    public static async Task OutOfOrderAsync(ReadModelSet main, int orders)
    {
        var sample = SampleOrders.Create(orders * 2).Take(orders).ToList();     // the first half: all of them are shipped
        await using var lab = await PrivateLab.CreateAsync(main);
        List<OrderEvent> sent = [];
        var delayed = 0;
        foreach (var (order, n) in sample.Select((o, i) => (o, i + 1)))
        {
            var events = await EventsAsync(lab.Models, [order]);
            if (n % 20 == 0) { events = [events[0], events[2], events[1]]; delayed++; }
            if (n % 10 == 5) events.Add(events[1]);
            if (n == orders - 1) events.RemoveAt(1);
            sent.AddRange(events);
        }
        lab.Publish(sent);
        Console.WriteLine($"{orders:N0} shipped orders. OrderPaid came after OrderShipped for {delayed}, came twice for {sent.GroupBy(e => e.EventId).Count(g => g.Count() > 1)}, never came for 1.");

        foreach (var ignoreVersions in new[] { true, false })
        {
            var models = lab.WithDatabase(ignoreVersions ? "arrival" : "version", ignoreVersions);
            await lab.UntilReadAsync(models, "v1");
            var views = await models.Store("v1").Orders.Find(FilterDefinition<OrderView>.Empty).ToListAsync();
            Console.WriteLine();
            Console.WriteLine(ignoreVersions ? "LAST ARRIVAL WINS" : "IN THE ORDER OF THE VERSION");
            foreach (var status in views.GroupBy(v => v.Status).OrderBy(g => g.Key)) Console.WriteLine($"  {status.Key,-8} {status.Count(),6:N0}");
            var backwards = views.Count(v => v.Status != OrderStatus.Shipped && v.ShippedAt is not null);
            Console.WriteLine($"  shipped, but the page says something else: {backwards}");
            Console.WriteLine($"  reported as incomplete: {string.Join(", ", (await models.Store("v1").GapsAsync()).Select(o => $"{o.OrderId} is at version {o.Version}, waiting: {string.Join(',', o.Pending.Select(p => p.Sequence))}"))}");
        }
    }

    /// <summary>Kafka deletes the first half of the topic, as retention does. Then v2 is built "from the beginning".</summary>
    public static async Task ShortRetentionAsync(ReadModelSet main, int orders)
    {
        await using var lab = await PrivateLab.CreateAsync(main);
        lab.Publish((await EventsAsync(lab.Models, SampleOrders.Create(orders))).OrderBy(e => e.OccurredAt));
        await lab.UntilReadAsync(lab.Models, "v1");
        var ends = await OrdersTopic.LagAsync(lab.Admin, main.Options.BootstrapServers, "nobody", lab.Topic);
        await lab.Admin.DeleteRecordsAsync(ends.Select(p => new TopicPartitionOffset(lab.Topic, p.Partition, p.End / 2)));
        Console.WriteLine($"v1 has read everything. Now the older half of the {ends.Sum(p => p.End):N0} events is deleted.");
        await lab.UntilReadAsync(lab.Models, "v2");
        var comparison = await lab.Models.Switch.SwitchAsync("v2", patience: TimeSpan.Zero);
        Console.WriteLine("lag of v2: 0");
        Print(comparison);
        Console.WriteLine($"orders with a gap in v2: {await lab.Models.Store("v2").Orders.CountDocumentsAsync(Builders<OrderView>.Filter.SizeGt(o => o.Pending, 0)):N0}");
        Console.WriteLine($"live: {await lab.Models.Switch.LiveAsync()}");
    }

    public static void Print(Comparison c) => Console.WriteLine(
        $"{c.Checked:N0} orders compared: missing {c.Missing:N0}, extra {c.Extra:N0}, different {c.Different:N0}{(c.Example is null ? "" : $"   e.g. {c.Example}")}");

    public static async Task<string> FindAsync(ReadModelSet models, string customerId)
    {
        var store = models.Store(await models.Switch.LiveAsync() ?? "v1");
        var page = await store.ListAsync(new HistoryFilter(CustomerId: customerId), 1);
        var phone = SampleOrders.Customer(SampleOrders.NumberOf(customerId)).Person.Phone;
        await models.Index(store.Generation).RefreshAsync();
        return $"{page.Total} orders, name in MongoDB: {page.Orders.FirstOrDefault()?.CustomerName}, found by phone in Elasticsearch: {(await models.Index(store.Generation).SearchAsync(phone, 100)).Count}";
    }

    public static async Task<List<OrderEvent>> EventsAsync(ReadModelSet models, IEnumerable<SampleOrder> orders)
    {
        var list = orders.ToList();
        var keys = await models.Vault.GetOrCreateKeysAsync([.. list.Select(o => o.CustomerId).Distinct()]);
        return [.. list.SelectMany(o => o.ToEvents(SampleOrders.Customer(SampleOrders.NumberOf(o.CustomerId)), keys[o.CustomerId]))];
    }
}

/// <summary>A topic, databases and indexes that exist only during one drill.</summary>
public sealed class PrivateLab : IAsyncDisposable
{
    private readonly ReadModelOptions _options;
    private readonly List<ReadModelSet> _all = [];

    private PrivateLab(ReadModelOptions options) => (_options, Models) = (options, null!);
    public ReadModelSet Models { get; private set; }
    public string Topic => _options.Topic;
    public IAdminClient Admin { get; private set; } = null!;

    public static async Task<PrivateLab> CreateAsync(ReadModelSet main)
    {
        var id = $"drill-{DateTime.UtcNow:HHmmss}";
        var lab = new PrivateLab(new ReadModelOptions
        {
            BootstrapServers = main.Options.BootstrapServers, Mongo = main.Options.Mongo, Elasticsearch = main.Options.Elasticsearch,
            Topic = $"orders-{id}", Database = id, Alias = id,
        });
        lab.Models = lab.Add(new ReadModelSet(lab._options));
        lab.Admin = lab.Models.KafkaAdmin();
        await OrdersTopic.CreateAsync(lab.Admin, lab.Topic);
        return lab;
    }

    /// <summary>The same topic, read into another place. The encryption keys come along.</summary>
    public ReadModelSet WithDatabase(string name, bool ignoreVersions)
    {
        var models = Add(new ReadModelSet(new ReadModelOptions
        {
            BootstrapServers = _options.BootstrapServers, Mongo = _options.Mongo, Elasticsearch = _options.Elasticsearch, Topic = Topic,
            Database = $"{_options.Database}-{name}", Alias = $"{_options.Alias}-{name}", IgnoreVersions = ignoreVersions,
        }));
        return models;
    }

    public void Publish(IEnumerable<OrderEvent> events)
    {
        using var publisher = new OrderPublisher(_options.BootstrapServers, Topic);
        publisher.PublishAll(events);
    }

    /// <summary>Runs a consumer until the lag is 0.</summary>
    public async Task UntilReadAsync(ReadModelSet models, string generation)
    {
        using var feed = new OrderFeed(models, generation, NullLogger.Instance);
        await feed.StartAsync(CancellationToken.None);
        while (feed.ExecuteTask is { IsCompleted: false } && await models.LagAsync(Admin, generation) > 0) await Task.Delay(100);
        await feed.StopAsync(CancellationToken.None);
        if (feed.ExecuteTask is { IsFaulted: true } failed) await failed;
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var models in _all)
        {
            foreach (var generation in await models.GenerationsAsync()) await models.Elastic.Indices.DeleteAsync(models.Index(generation).Name, d => d.IgnoreUnavailable());
            await models.Database.Client.DropDatabaseAsync(models.Options.Database);
        }
        await Admin.DeleteTopicsAsync([Topic]);
        Admin.Dispose();
    }

    private ReadModelSet Add(ReadModelSet models) { _all.Add(models); return models; }
}
