using System.Net.Http.Json;
using Confluent.Kafka;
using Confluent.Kafka.Admin;
using Confluent.SchemaRegistry;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.Extensions.Logging.Abstractions;
using ShopFlow.Streaming;
using Testcontainers.Kafka;

[assembly: AssemblyFixture(typeof(ShopFlow.Lab10.Tests.LabFixture))]

namespace ShopFlow.Lab10.Tests;

/// <summary>One broker and one schema registry for the whole test run (needs Docker).</summary>
public sealed class LabFixture : IAsyncLifetime
{
    private readonly KafkaContainer _kafka = new KafkaBuilder("apache/kafka:4.4.0")
        .WithEnvironment("KAFKA_HEAP_OPTS", "-Xms256m -Xmx384m")
        .WithEnvironment("KAFKA_AUTO_CREATE_TOPICS_ENABLE", "false")
        .WithEnvironment("KAFKA_GROUP_CONSUMER_MIN_HEARTBEAT_INTERVAL_MS", "1000")
        .WithEnvironment("KAFKA_GROUP_CONSUMER_HEARTBEAT_INTERVAL_MS", "1000")
        .Build();

    // In-memory storage is enough here: the schemas live as long as the test run.
    private readonly IContainer _registry = new ContainerBuilder("apicurio/apicurio-registry:3.4.1")
        .WithPortBinding(8080, assignRandomHostPort: true)
        .WithPortBinding(9000, assignRandomHostPort: true)
        .WithEnvironment("APICURIO_RULES_GLOBAL_COMPATIBILITY", "BACKWARD_TRANSITIVE")
        .WithCreateParameterModifier(p => p.HostConfig!.Memory = 512L * 1024 * 1024)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(9000).ForPath("/health/ready")))
        .Build();

    public string Servers => _kafka.GetBootstrapAddress();
    public string RegistryUrl => $"http://{_registry.Hostname}:{_registry.GetMappedPublicPort(8080)}/apis/ccompat/v7";
    public ISchemaRegistryClient Registry { get; private set; } = null!;
    public HttpClient Http { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        await Task.WhenAll(_kafka.StartAsync(), _registry.StartAsync());
        Registry = new CachedSchemaRegistryClient(new SchemaRegistryConfig { Url = RegistryUrl });
        Http = new HttpClient { BaseAddress = new Uri(RegistryUrl + "/") };

        // The first group ever makes Kafka create __consumer_offsets. Until that is loaded, group requests fail.
        using var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = Servers }).Build();
        await OrdersTopic.CreateAsync(admin, "warm-up", partitions: 1);
        for (var attempt = 1; ; attempt++)
        {
            var group = new ConsumerGroupTopicPartitionOffsets("warm-up", [new TopicPartitionOffset("warm-up", 0, 0)]);
            try { await admin.AlterConsumerGroupOffsetsAsync([group]); return; }
            catch (KafkaException) when (attempt < 100) { await Task.Delay(200); }
        }
    }

    public async ValueTask DisposeAsync()
    {
        Registry?.Dispose();
        Http?.Dispose();
        await Task.WhenAll(_kafka.DisposeAsync().AsTask(), _registry.DisposeAsync().AsTask());
    }
}

/// <summary>Every test gets its own topic, and so its own subject and group.</summary>
public abstract class LabTest(LabFixture lab) : IAsyncLifetime
{
    private readonly List<IDisposable> _open = [];
    private readonly string _folder = Directory.CreateTempSubdirectory("lab10-").FullName;

    protected static CancellationToken Ct => TestContext.Current.CancellationToken;
    protected LabFixture Lab { get; } = lab;
    protected string Topic { get; } = $"orders-{Guid.NewGuid():N}";
    protected string Subject => OrderSchemas.SubjectOf(Topic);
    protected string DeadLetterTopic => OrdersTopic.DeadLettersOf(Topic, "billing");
    protected IAdminClient Admin { get; } = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = lab.Servers }).Build();

    /// <summary>The state of the world before the ticket: the topic exists, version 1 is registered.</summary>
    public async ValueTask InitializeAsync()
    {
        await OrdersTopic.CreateAsync(Admin, Topic, "billing", partitions: 3);
        await RegisterAsync(OrderSchemas.Text("order-event.v1.avsc"));
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var thing in Enumerable.Reverse(_open))
        {
            if (thing is OrderConsumer consumer) await consumer.StopAsync(CancellationToken.None);
            thing.Dispose();
        }
        Admin.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    protected T Keep<T>(T thing) where T : IDisposable { _open.Add(thing); return thing; }

    protected async Task RegisterAsync(string schema, string? subject = null)
    {
        using var response = await Lab.Http.PostAsJsonAsync($"subjects/{subject ?? Subject}/versions", new { schema }, Ct);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync(Ct));
    }

    protected async Task SetLevelAsync(string level, string? subject = null) =>
        (await Lab.Http.PutAsJsonAsync($"config/{subject ?? Subject}", new { compatibility = level }, Ct)).EnsureSuccessStatusCode();

    /// <summary>The night of the ticket: checks off, the number becomes an object. This puts the swapped schema into the registry.</summary>
    protected async Task RegisterSwapWithoutChecksAsync()
    {
        await SetLevelAsync("NONE");
        await RegisterAsync(OrderSchemas.Text("order-event.v2-swap.avsc"));
    }

    protected OrderPublisher Publisher(Avro.RecordSchema schema) => Keep(new OrderPublisher(Lab.Servers, Lab.Registry, Topic, schema));
    protected OrderReader Reader(Avro.RecordSchema mine) => new(Lab.Registry, mine);
    protected Ledger NewLedger(params string[] currencies) => Keep(new Ledger(Path.Combine(_folder, $"{Guid.NewGuid():N}.db"), currencies));

    protected ConsumerOptions Options(OnPoison onPoison = OnPoison.ParkOrder) => new()
    {
        BootstrapServers = Lab.Servers, Registry = Lab.RegistryUrl, Topic = Topic, GroupId = "billing", OnPoison = onPoison, RetryDelay = TimeSpan.FromMilliseconds(20),
    };

    protected DeadLetters NewDeadLetters() => Keep(new DeadLetters(Lab.Servers, Topic, "billing"));

    protected async Task<OrderConsumer> StartAsync(Ledger ledger, IOrderReader reader, OnPoison onPoison = OnPoison.ParkOrder)
    {
        var consumer = Keep(new OrderConsumer(Options(onPoison), reader, ledger, NewDeadLetters(), NullLogger<OrderConsumer>.Instance));
        await consumer.StartAsync(Ct);
        return consumer;
    }

    protected static OrderEvent Event(string order, int sequence, long value = 100_000, string currency = "VND") => new(
        Guid.CreateVersion7(), order, sequence, (OrderEventType)sequence, "VN", new Money(value, currency), new DateTimeOffset(2026, 12, 25, 0, 0, 0, TimeSpan.Zero));

    protected async Task<long> LagAsync() => (await Admin.LagAsync(Lab.Servers, "billing", Topic)).Sum(p => p.Lag);

    protected static async Task UntilAsync(Func<Task<bool>> condition, string what)
    {
        for (var i = 0; i < 600; i++)
        {
            if (await condition()) return;
            await Task.Delay(50, Ct);
        }
        Assert.Fail($"waited 30 s until {what}");
    }

    protected static Task UntilAsync(Func<bool> condition, string what) => UntilAsync(() => Task.FromResult(condition()), what);

    protected List<ConsumeResult<string, byte[]>> ReadDeadLetters()
    {
        using var consumer = new ConsumerBuilder<string, byte[]>(new ConsumerConfig { BootstrapServers = Lab.Servers, GroupId = "test-reader", EnableAutoCommit = false }).Build();
        var partitions = Enumerable.Range(0, 3).Select(p => new TopicPartition(DeadLetterTopic, p)).ToArray();
        var left = partitions.Sum(p => consumer.QueryWatermarkOffsets(p, TimeSpan.FromSeconds(10)).High.Value);
        consumer.Assign(partitions.Select(p => new TopicPartitionOffset(p, Offset.Beginning)));
        List<ConsumeResult<string, byte[]>> all = [];
        while (left-- > 0) all.Add(consumer.Consume(TimeSpan.FromSeconds(10)) ?? throw new TimeoutException());
        return all;
    }

    protected static string Header(ConsumeResult<string, byte[]> record, string name) => System.Text.Encoding.UTF8.GetString(record.Message.Headers.GetLastBytes(name));
}
