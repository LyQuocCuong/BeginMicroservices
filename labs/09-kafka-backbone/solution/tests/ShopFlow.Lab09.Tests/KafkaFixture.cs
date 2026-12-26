using Confluent.Kafka;
using Confluent.Kafka.Admin;
using Microsoft.Extensions.Logging.Abstractions;
using ShopFlow.Streaming;
using Testcontainers.Kafka;

[assembly: AssemblyFixture(typeof(ShopFlow.Lab09.Tests.KafkaFixture))]

namespace ShopFlow.Lab09.Tests;

/// <summary>One Kafka broker for the whole test run (needs Docker). One broker is enough here; the drills use three.</summary>
public sealed class KafkaFixture : IAsyncLifetime
{
    private readonly KafkaContainer _container = new KafkaBuilder("apache/kafka:4.4.0")
        .WithEnvironment("KAFKA_HEAP_OPTS", "-Xms256m -Xmx384m")
        .WithEnvironment("KAFKA_AUTO_CREATE_TOPICS_ENABLE", "false")
        .WithEnvironment("KAFKA_GROUP_CONSUMER_MIN_HEARTBEAT_INTERVAL_MS", "1000")   // rebalances are done over heartbeats: 5 s by default
        .WithEnvironment("KAFKA_GROUP_CONSUMER_HEARTBEAT_INTERVAL_MS", "1000")
        .Build();

    public string Servers => _container.GetBootstrapAddress();

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        // The first group ever makes Kafka create its internal topic __consumer_offsets. Until that is loaded, group requests fail.
        using var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = Servers }).Build();
        await OrdersTopic.CreateAsync(admin, "warm-up", partitions: 1, replicas: 1, minInSync: 1);
        for (var attempt = 1; ; attempt++)
        {
            var group = new ConsumerGroupTopicPartitionOffsets("warm-up", [new TopicPartitionOffset("warm-up", 0, 0)]);
            try { await admin.AlterConsumerGroupOffsetsAsync([group]); return; }
            catch (KafkaException) when (attempt < 100) { await Task.Delay(200); }
        }
    }

    public ValueTask DisposeAsync() => _container.DisposeAsync();

    /// <summary>Runs one of the Java tools that come with Kafka, inside the container.</summary>
    public async Task<string> ToolAsync(string command, CancellationToken ct)
    {
        var result = await _container.ExecAsync(["sh", "-c", $"export KAFKA_HEAP_OPTS=-Xmx128m KAFKA_JVM_PERFORMANCE_OPTS='-XX:+UseSerialGC -XX:TieredStopAtLevel=1'; cd /opt/kafka/bin && {command}"], ct);
        result.ExitCode.ShouldBe(0, result.Stderr);
        return result.Stdout;
    }
}

/// <summary>Every test gets its own topic AND its own group: two tests in one group would steal each other's partitions.</summary>
public abstract class KafkaTest(KafkaFixture kafka) : IAsyncLifetime
{
    private readonly List<string> _files = [];

    protected static CancellationToken Ct => TestContext.Current.CancellationToken;
    protected KafkaFixture Kafka { get; } = kafka;
    protected string Topic { get; } = $"orders-{Guid.NewGuid():N}";
    protected string Team => $"team-{Topic}";
    protected IAdminClient Admin { get; } = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = kafka.Servers }).Build();
    protected GroupOffsets Offsets => new(Admin, Kafka.Servers);

    public async ValueTask InitializeAsync() => await CreateTopicAsync(Topic, partitions: 4);

    public ValueTask DisposeAsync()
    {
        Admin.Dispose();
        foreach (var file in _files)
            foreach (var part in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(file) + "*")) File.Delete(part);
        return ValueTask.CompletedTask;
    }

    protected Task CreateTopicAsync(string name, int partitions, int minInSync = 1) =>
        OrdersTopic.CreateAsync(Admin, name, partitions, replicas: 1, minInSync);

    protected SalesStore NewStore()
    {
        _files.Add(Path.Combine(Path.GetTempPath(), $"lab09-{Guid.NewGuid():N}.db"));
        return new SalesStore(_files[^1]);
    }

    protected OrderFeed NewFeed(SalesStore store, string group, Action<FeedOptions>? change = null)
    {
        var options = new FeedOptions { BootstrapServers = Kafka.Servers, Topic = Topic, GroupId = group };
        change?.Invoke(options);
        return new OrderFeed(options, store, NullLogger<OrderFeed>.Instance);
    }

    protected static OrderEvent[] Sample(int orders, DateTimeOffset? from = null, DateTimeOffset? to = null) =>
        [.. SampleOrders.Create(orders, from ?? DateTimeOffset.UtcNow.AddHours(-1), to ?? DateTimeOffset.UtcNow)];

    /// <summary>The partition each event landed in.</summary>
    protected async Task<int[]> PublishAsync(IEnumerable<OrderEvent> events, string? topic = null, Func<OrderEvent, string>? key = null)
    {
        using var publisher = new OrderPublisher(OrderPublisher.Settings(Kafka.Servers), topic ?? Topic, key);
        var results = await Task.WhenAll(events.Select(e => publisher.PublishAsync(e, Ct)));
        return [.. results.Select(r => r.Partition.Value)];
    }

    protected static async Task UntilAsync(Func<bool> condition, string what)
    {
        for (var i = 0; i < 600 && !condition(); i++) await Task.Delay(50, Ct);
        condition().ShouldBeTrue($"waited 30 s until {what}");
    }

    protected async Task<long> LagAsync(string group) => (await Offsets.LagAsync(group, Topic)).Sum(p => p.Lag);
}
