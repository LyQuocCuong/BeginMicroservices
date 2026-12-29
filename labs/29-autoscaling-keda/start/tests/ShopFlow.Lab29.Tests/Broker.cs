using Confluent.Kafka;
using Confluent.Kafka.Admin;
using Npgsql;
using Testcontainers.Kafka;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(ShopFlow.Lab29.Tests.Broker))]

namespace ShopFlow.Lab29.Tests;

/// <summary>A real Kafka and a real PostgreSQL for the whole test run. Needs Docker.</summary>
public sealed class Broker : IAsyncLifetime
{
    private readonly KafkaContainer _kafka = new KafkaBuilder("apache/kafka:4.4.0")
        .WithEnvironment("KAFKA_HEAP_OPTS", "-Xms256m -Xmx384m")
        .WithEnvironment("KAFKA_AUTO_CREATE_TOPICS_ENABLE", "false")
        .WithEnvironment("KAFKA_GROUP_CONSUMER_MIN_HEARTBEAT_INTERVAL_MS", "1000")   // rebalances travel with heartbeats: 5 s by default
        .WithEnvironment("KAFKA_GROUP_CONSUMER_HEARTBEAT_INTERVAL_MS", "1000")
        .Build();
    private readonly PostgreSqlContainer _database = new PostgreSqlBuilder("postgres:18.6").Build();

    public string Kafka => _kafka.GetBootstrapAddress();

    public async ValueTask InitializeAsync()
    {
        await Task.WhenAll(_kafka.StartAsync(), _database.StartAsync());
        // The first group ever makes Kafka create its internal topic for offsets. Until that is there, group requests fail.
        using var admin = Admin();
        await CreateTopic("warm-up");
        for (var attempt = 1; ; attempt++)
        {
            try { await admin.AlterConsumerGroupOffsetsAsync([new("warm-up", [new("warm-up", 0, 0)])]); return; }
            catch (KafkaException) when (attempt < 100) { await Task.Delay(200); }
        }
    }

    public async ValueTask DisposeAsync() { await _kafka.DisposeAsync(); await _database.DisposeAsync(); }

    public async Task CreateTopic(string name)
    {
        using var admin = Admin();
        await admin.CreateTopicsAsync([new TopicSpecification { Name = name, NumPartitions = 12, ReplicationFactor = 1 }]);
    }

    /// <summary>How many messages this group has told Kafka to be done.</summary>
    public async Task<long> Committed(string group, string topic)
    {
        using var admin = Admin();
        var result = await admin.ListConsumerGroupOffsetsAsync([new(group, null)]);
        return result.Single().Partitions.Where(p => p.Topic == topic && p.Offset != Offset.Unset).Sum(p => p.Offset.Value);
    }

    /// <summary>A database of its own for each test, with the table of the lab.</summary>
    public async Task<string> CreateDatabase(string name)
    {
        await Sql(_database.GetConnectionString(), $"CREATE DATABASE \"{name}\"");
        var address = new NpgsqlConnectionStringBuilder(_database.GetConnectionString()) { Database = name, MaxPoolSize = 4 }.ConnectionString;
        await Sql(address, "CREATE TABLE labels (order_id text PRIMARY KEY, pod text NOT NULL, times int NOT NULL DEFAULT 1)");
        return address;
    }

    public static async Task<object?> Sql(string address, string sql)
    {
        await using var connection = new NpgsqlConnection(address);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteScalarAsync();
    }

    private IAdminClient Admin() => new AdminClientBuilder(new AdminClientConfig { BootstrapServers = Kafka }).Build();
}
