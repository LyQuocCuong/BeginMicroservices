using StackExchange.Redis;
using Testcontainers.Redis;

namespace ShopFlow.Lab06.Tests;

/// <summary>One Redis on a free port for all tests that need it. They run one after the other (one of them freezes it).</summary>
public sealed class RedisFixture : IAsyncLifetime
{
    public RedisContainer Container { get; } = new RedisBuilder("redis:8.8.6-alpine").Build();
    public IDatabase Database { get; private set; } = null!;
    private ConnectionMultiplexer? _connection;

    public async ValueTask InitializeAsync()
    {
        await Container.StartAsync();
        _connection = await ConnectionMultiplexer.ConnectAsync(Container.GetConnectionString());
        Database = _connection.GetDatabase();
    }

    public string[] Settings(string prefix) =>
        ["--RateLimiting:Redis", Container.GetConnectionString(), "--RateLimiting:KeyPrefix", prefix, "--RateLimiting:Replicas", "3"];

    public async ValueTask DisposeAsync()
    {
        if (_connection is not null) await _connection.DisposeAsync();
        await Container.DisposeAsync();
    }
}

[CollectionDefinition(Name)]
public sealed class RedisTests : ICollectionFixture<RedisFixture>
{
    public const string Name = "Redis";
}
