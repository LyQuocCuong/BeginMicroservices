using Confluent.Kafka;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.Extensions.Logging.Abstractions;
using ShopFlow.ReadModels;
using Testcontainers.Kafka;
using Testcontainers.MongoDb;

[assembly: AssemblyFixture(typeof(ShopFlow.Lab12.Tests.Backends))]

namespace ShopFlow.Lab12.Tests;

/// <summary>Kafka, MongoDB and Elasticsearch for the whole test run (needs Docker, about 2 GB).</summary>
public sealed class Backends : IAsyncLifetime
{
    private readonly KafkaContainer _kafka = new KafkaBuilder("apache/kafka:4.4.0")
        .WithEnvironment("KAFKA_HEAP_OPTS", "-Xms256m -Xmx384m")
        .WithEnvironment("KAFKA_AUTO_CREATE_TOPICS_ENABLE", "false")
        .WithEnvironment("KAFKA_GROUP_CONSUMER_MIN_HEARTBEAT_INTERVAL_MS", "1000")   // a consumer gets its partitions with a heartbeat: 5 s by default
        .WithEnvironment("KAFKA_GROUP_CONSUMER_HEARTBEAT_INTERVAL_MS", "1000")
        .Build();
    private readonly MongoDbContainer _mongo = new MongoDbBuilder("mongo:8.0.40").WithUsername("").WithPassword("")      // no login: starts once, not twice
        .WithCommand("--wiredTigerCacheSizeGB", "0.25").Build();
    private readonly IContainer _elastic = new ContainerBuilder("elasticsearch:9.5.8")
        .WithEnvironment("discovery.type", "single-node")
        .WithEnvironment("xpack.security.enabled", "false")
        .WithEnvironment("xpack.ml.enabled", "false")
        .WithEnvironment("ES_JAVA_OPTS", "-Xms512m -Xmx512m")
        .WithPortBinding(9200, assignRandomHostPort: true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(9200).ForPath("/_cluster/health?wait_for_status=yellow&timeout=1s")))
        .Build();

    public async ValueTask InitializeAsync() => await Task.WhenAll(_kafka.StartAsync(), _mongo.StartAsync(), _elastic.StartAsync());

    public async ValueTask DisposeAsync() => await Task.WhenAll(_kafka.DisposeAsync().AsTask(), _mongo.DisposeAsync().AsTask(), _elastic.DisposeAsync().AsTask());

    /// <summary>A topic, a database and an alias that no other test uses.</summary>
    public ReadModelSet NewReadModels()
    {
        var id = Guid.NewGuid().ToString("N")[..12];
        return new ReadModelSet(new ReadModelOptions
        {
            BootstrapServers = _kafka.GetBootstrapAddress(),
            Mongo = _mongo.GetConnectionString(),
            Elasticsearch = $"http://{_elastic.Hostname}:{_elastic.GetMappedPublicPort(9200)}",
            Topic = $"orders-{id}", Database = $"db-{id}", Alias = $"orders-{id}",
        });
    }
}

public abstract class ReadModelTest(Backends backends)
{
    protected static CancellationToken Ct => TestContext.Current.CancellationToken;
    protected ReadModelSet Models { get; } = backends.NewReadModels();

    /// <summary>What Ordering would publish for these orders.</summary>
    protected async Task<OrderEvent[]> EventsAsync(params SampleOrder[] orders)
    {
        var keys = await Models.Vault.GetOrCreateKeysAsync([.. orders.Select(o => o.CustomerId).Distinct()], Ct);
        return [.. orders.SelectMany(o => o.ToEvents(SampleOrders.Customer(SampleOrders.NumberOf(o.CustomerId)), keys[o.CustomerId]))];
    }

    /// <summary>Writes to both stores of a generation without Kafka.</summary>
    protected async Task SaveAsync(string generation, params OrderEvent[] events)
    {
        await Models.CreateAsync(generation, Ct);
        await Models.Index(generation).SaveAsync(await Models.Store(generation).SaveAsync(events, Ct), Ct);
        await Models.Index(generation).RefreshAsync(Ct);
    }

    /// <summary>Runs the real consumer until it has read everything.</summary>
    protected async Task FeedAsync(string generation)
    {
        using var admin = Models.KafkaAdmin();
        using var feed = new OrderFeed(Models, generation, NullLogger.Instance);
        await feed.StartAsync(Ct);
        while (feed.ExecuteTask is { IsCompleted: false } && await Models.LagAsync(admin, generation) > 0)
            await Task.Delay(50, Ct);
        await feed.StopAsync(Ct);
        if (feed.ExecuteTask is { IsFaulted: true } failed) await failed;
        await Models.Index(generation).RefreshAsync(Ct);
    }

    protected async Task PublishAsync(params OrderEvent[] events)
    {
        using (var admin = Models.KafkaAdmin()) await OrdersTopic.CreateAsync(admin, Models.Options.Topic);
        using var publisher = new OrderPublisher(Models.Options.BootstrapServers, Models.Options.Topic);
        publisher.PublishAll(events);
    }
}

public static class Some
{
    /// <summary>Placed, paid by card and sent with GHN, unless the test says otherwise.</summary>
    public static SampleOrder Order(string id, int customer = 1, string method = "card", string carrier = "GHN", int day = 1)
    {
        var at = new DateTimeOffset(2026, 12, day, 9, 0, 0, TimeSpan.Zero);
        return new SampleOrder(id, SampleOrders.Customer(customer).Id, [new OrderLine("SKU-0001", "Product 1", 2, 55_000m)],
            at, at.AddMinutes(5), method, at.AddDays(1), carrier, $"{carrier}-{id}");
    }
}
