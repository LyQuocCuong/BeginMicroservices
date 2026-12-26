using Confluent.Kafka;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using DotNet.Testcontainers.Networks;
using Npgsql;
using ShopFlow.Cdc;
using ShopFlow.Ordering;
using Testcontainers.Kafka;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(ShopFlow.Lab11.Tests.CdcFixture))]

namespace ShopFlow.Lab11.Tests;

/// <summary>PostgreSQL, one Kafka broker and one Connect worker for the whole run. Inside the network they have the names of docker-compose.yml.</summary>
public sealed class CdcFixture : IAsyncLifetime
{
    private readonly INetwork _network;
    private readonly PostgreSqlContainer _postgres;
    private readonly KafkaContainer _kafka;
    private readonly IContainer _connect;

    public CdcFixture()
    {
        _network = new NetworkBuilder().Build();
        _postgres = Postgres("sf11-postgres");
        _kafka = new KafkaBuilder("apache/kafka:4.4.0").WithNetwork(_network).WithListener("sf11-kafka:19092")
            .WithEnvironment("KAFKA_HEAP_OPTS", "-Xms256m -Xmx384m").WithEnvironment("KAFKA_AUTO_CREATE_TOPICS_ENABLE", "false").Build();
        _connect = new ContainerBuilder("quay.io/debezium/connect:3.8.0.Final").WithNetwork(_network).WithPortBinding(8083, assignRandomHostPort: true)
            .WithEnvironment(new Dictionary<string, string>
            {
                ["HEAP_OPTS"] = "-Xms256m -Xmx512m", ["BOOTSTRAP_SERVERS"] = "sf11-kafka:19092", ["GROUP_ID"] = "test-connect",
                ["CONFIG_STORAGE_TOPIC"] = "connect.configs", ["OFFSET_STORAGE_TOPIC"] = "connect.offsets", ["STATUS_STORAGE_TOPIC"] = "connect.status",
                ["OFFSET_FLUSH_INTERVAL_MS"] = "1000",
                ["CONFIG_STORAGE_REPLICATION_FACTOR"] = "1", ["OFFSET_STORAGE_REPLICATION_FACTOR"] = "1", ["STATUS_STORAGE_REPLICATION_FACTOR"] = "1",
                ["CONNECT_CONFIG_PROVIDERS"] = "env", ["CDC_PASSWORD"] = "cdc-demo",
                ["CONNECT_CONFIG_PROVIDERS_ENV_CLASS"] = "org.apache.kafka.common.config.provider.EnvVarConfigProvider",
            })
            .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(8083).ForPath("/connectors"))).Build();
    }

    public string Kafka => _kafka.GetBootstrapAddress();
    public ConnectClient Connect { get; private set; } = null!;

    /// <summary>Testcontainers turns synchronous_commit off; then pg_current_wal_lsn() lags behind what was committed.</summary>
    public PostgreSqlContainer Postgres(string name, params string[] settings) => new PostgreSqlBuilder("postgres:17-alpine")
        .WithNetwork(_network).WithNetworkAliases(name)
        .WithCommand(["-c", "wal_level=logical", "-c", "max_replication_slots=40", "-c", "max_wal_senders=40", "-c", "max_connections=300", "-c", "synchronous_commit=on", .. settings.SelectMany(s => new[] { "-c", s })])
        .Build();

    public async ValueTask InitializeAsync()
    {
        await _network.CreateAsync();
        await Task.WhenAll(_postgres.StartAsync(), _kafka.StartAsync());
        await _connect.StartAsync();
        Connect = new ConnectClient(new Uri($"http://{_connect.Hostname}:{_connect.GetMappedPublicPort(8083)}/"));
    }

    public Task<NpgsqlDataSource> NewDatabaseAsync(string name) => NewDatabaseAsync(_postgres, name);

    public static async Task<NpgsqlDataSource> NewDatabaseAsync(PostgreSqlContainer server, string name)
    {
        await using (var admin = NpgsqlDataSource.Create(server.GetConnectionString()))
        await using (var create = admin.CreateCommand($"CREATE DATABASE {name}")) await create.ExecuteNonQueryAsync();
        return NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder(server.GetConnectionString()) { Database = name, MaxPoolSize = 10 });
    }

    public async ValueTask DisposeAsync()
    {
        Connect?.Dispose();
        await Task.WhenAll(_connect.DisposeAsync().AsTask(), _kafka.DisposeAsync().AsTask(), _postgres.DisposeAsync().AsTask());
        await _network.DisposeAsync();
    }
}

/// <summary>Every test has its own database, slot, connector and topics, so the tests can run side by side.</summary>
public abstract class CdcTest(CdcFixture lab) : IAsyncLifetime
{
    private readonly List<string> _connectors = [];

    protected static CancellationToken Ct => TestContext.Current.CancellationToken;
    protected CdcFixture Lab { get; } = lab;
    protected ConnectClient Connect => Lab.Connect;
    protected string Id { get; } = $"t{Guid.NewGuid():N}"[..12];
    protected string Slot => $"{Id}_outbox";
    /// <summary>Where the events land: aggregatetype "orders" becomes &lt;Id&gt;.orders.v1.</summary>
    protected string OrdersTopic => $"{Id}.orders.v1";
    protected NpgsqlDataSource Db { get; private set; } = null!;
    protected OrderStore Orders => new(Db);

    public virtual async ValueTask InitializeAsync()
    {
        Db = await OpenDatabaseAsync();
        await OrderingDatabase.CreateAsync(Db, ct: Ct);
        await Topics.CreateAsync(Lab.Kafka, OrdersTopic);
    }

    protected virtual Task<NpgsqlDataSource> OpenDatabaseAsync() => Lab.NewDatabaseAsync(Id);

    public virtual async ValueTask DisposeAsync()
    {
        foreach (var name in _connectors) await Connect.DeleteAsync(name);
        await Db.DisposeAsync();
    }

    /// <summary>The connector file of the lab, moved to the names of this test. Nothing else is changed.</summary>
    protected async Task<string> StartOutboxAsync(Action<Dictionary<string, string>>? change = null)
    {
        var config = ConnectClient.Load("outbox");
        config.Keys.ShouldContain("transforms", "without the Outbox Event Router the topic would get raw row changes");
        (config["database.dbname"], config["slot.name"], config["topic.prefix"]) = (Id, Slot, Id);
        Replace("predicates.isOutbox.pattern", "ordering\\.", $"{Id}\\.");
        Replace("transforms.outbox.route.topic.replacement", "", $"{Id}.");
        change?.Invoke(config);
        await StartAsync($"{Id}-outbox", config);
        await UntilSlotIsReadAsync();
        return $"{Id}-outbox";

        void Replace(string key, string old, string with)
        {
            if (config.TryGetValue(key, out var value) && value.StartsWith(old, StringComparison.Ordinal)) config[key] = with + value[old.Length..];
        }
    }

    protected async Task StartAsync(string name, Dictionary<string, string> config)
    {
        _connectors.Add(name);
        await Connect.PutAsync(name, config, Ct);
        await Connect.UntilRunningAsync(name, Ct);
    }

    protected Task UntilSlotIsReadAsync() => UntilAsync(async () =>
        await NumberAsync($"SELECT count(*) FROM pg_replication_slots WHERE slot_name = '{Slot}' AND active") == 1, "the connector reads the slot");

    /// <summary>Reads a topic from the beginning until <paramref name="count"/> records came. Fewer within 20 s is a failure.</summary>
    protected List<ConsumeResult<string, string>> Read(string topic, int count)
    {
        using var consumer = new ConsumerBuilder<string, string>(new ConsumerConfig { BootstrapServers = Lab.Kafka, GroupId = $"{topic}-reader", EnableAutoCommit = false })
            .SetLogHandler((_, _) => { }).Build();
        consumer.Assign(Enumerable.Range(0, Topics.Partitions).Select(p => new TopicPartitionOffset(topic, p, Offset.Beginning)));
        var (records, end) = (new List<ConsumeResult<string, string>>(), DateTime.UtcNow.AddSeconds(20));
        while (records.Count < count && DateTime.UtcNow < end)
            if (consumer.Consume(TimeSpan.FromMilliseconds(50)) is { } r) records.Add(r);
        records.Count.ShouldBeGreaterThanOrEqualTo(count, $"records in {topic}");
        return records;
    }

    protected async Task<long> NumberAsync(string sql, NpgsqlDataSource? db = null)
    {
        await using var command = (db ?? Db).CreateCommand(sql);
        return Convert.ToInt64(await command.ExecuteScalarAsync(Ct));
    }

    protected async Task RunAsync(string sql, NpgsqlDataSource? db = null)
    {
        await using var command = (db ?? Db).CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }

    protected static async Task UntilAsync(Func<Task<bool>> condition, string what)
    {
        for (var i = 0; i < 400; i++)
        {
            if (await condition()) return;
            await Task.Delay(50, Ct);
        }
        throw new TimeoutException($"waited 20 s until {what}");
    }
}
