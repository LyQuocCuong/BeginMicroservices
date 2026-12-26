using System.Net;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Npgsql;
using ShopFlow.Tests;
using Testcontainers.Kafka;
using Testcontainers.MongoDb;
using Testcontainers.PostgreSql;
using Testcontainers.Redis;

[assembly: AssemblyFixture(typeof(ShopFlow.Component.Tests.Stores))]
[assembly: Xunit.v3.Parallelization(Mode = Xunit.Sdk.ParallelMode.None)]   // some tests freeze a container

namespace ShopFlow.Component.Tests;

/// <summary>The same images as in the AppHost, once for the whole test run.</summary>
public sealed class Stores : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine").WithCommand("-c", "max_connections=300").Build();

    public RedisContainer Redis { get; } = new RedisBuilder("redis:8.8.6-alpine").Build();
    public MongoDbContainer Mongo { get; } = new MongoDbBuilder("mongo:8.0.40").WithUsername("").WithPassword("").WithCommand("--wiredTigerCacheSizeGB", "0.25").Build();
    public KafkaContainer Kafka { get; } = new KafkaBuilder("apache/kafka:4.4.0")
        .WithEnvironment("KAFKA_HEAP_OPTS", "-Xms256m -Xmx384m")
        .WithEnvironment("KAFKA_AUTO_CREATE_TOPICS_ENABLE", "false")
        .WithEnvironment("KAFKA_GROUP_CONSUMER_MIN_SESSION_TIMEOUT_MS", "6000")
        .WithEnvironment("KAFKA_GROUP_CONSUMER_SESSION_TIMEOUT_MS", "6000")
        .WithEnvironment("KAFKA_GROUP_CONSUMER_MIN_HEARTBEAT_INTERVAL_MS", "1000")
        .WithEnvironment("KAFKA_GROUP_CONSUMER_HEARTBEAT_INTERVAL_MS", "1000")
        .Build();

    /// <summary>The development server, like in the AppHost: one process, state in memory.</summary>
    public IContainer Temporal { get; } = new ContainerBuilder("temporalio/temporal:1.11.0")
        .WithCommand("server", "start-dev", "--ip", "0.0.0.0", "--headless", "--log-level", "error")
        .WithPortBinding(7233, true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilCommandIsCompleted("temporal", "operator", "cluster", "health"))
        .Build();
    public string TemporalAddress => $"{Temporal.Hostname}:{Temporal.GetMappedPublicPort(7233)}";

    public async ValueTask InitializeAsync() =>
        await Task.WhenAll(_postgres.StartAsync(), Redis.StartAsync(), Mongo.StartAsync(), Kafka.StartAsync(), Temporal.StartAsync());

    public async ValueTask DisposeAsync() =>
        await Task.WhenAll(_postgres.DisposeAsync().AsTask(), Redis.DisposeAsync().AsTask(), Mongo.DisposeAsync().AsTask(), Kafka.DisposeAsync().AsTask(),
            Temporal.DisposeAsync().AsTask());

    /// <summary>An empty database that no other test uses.</summary>
    public async Task<string> NewDatabaseAsync(CancellationToken ct)
    {
        var name = $"test_{Guid.NewGuid():N}";
        await using var connection = new NpgsqlConnection(_postgres.GetConnectionString());
        await connection.OpenAsync(ct);
        await using var create = new NpgsqlCommand($"CREATE DATABASE {name}", connection);
        await create.ExecuteNonQueryAsync(ct);
        return new NpgsqlConnectionStringBuilder(_postgres.GetConnectionString()) { Database = name }.ConnectionString;
    }
}

public static class ServiceHostExtensions
{
    public static async Task<ServiceHost> ReadyAsync(this ServiceHost host, CancellationToken ct)
    {
        await Eventually.HoldsAsync(async () => (await host.Client.GetAsync("/health/ready", ct)).StatusCode.ShouldBe(HttpStatusCode.OK), ct);
        return host;
    }
}
