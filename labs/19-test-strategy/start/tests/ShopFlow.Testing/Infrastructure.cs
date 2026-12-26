using System.Collections.Concurrent;
using ShopFlow.Messaging;
using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;

namespace ShopFlow.Testing;

/// <summary>
/// One database server and one broker for the whole test run, because starting them costs seconds. Every test gets its own
/// database and its own queues on them, because that costs milliseconds, and no test can see the data of another one.
/// </summary>
public sealed class Infrastructure : IAsyncDisposable
{
    private readonly Lazy<Task<PostgreSqlContainer>> postgres = new(async () =>
    {
        var container = new PostgreSqlBuilder("postgres:17-alpine").WithCommand("-c", "fsync=off", "-c", "max_connections=300").Build();
        await container.StartAsync();
        return container;
    });

    private readonly Lazy<Task<RabbitMqContainer>> rabbitmq = new(async () =>
    {
        var container = new RabbitMqBuilder("rabbitmq:4.4").Build();
        await container.StartAsync();
        return container;
    });

    /// <summary>Starts both now, at the same time. Whoever needs only one just asks for it.</summary>
    public Task StartAsync() => Task.WhenAll(postgres.Value, rabbitmq.Value);

    public async Task<string> NewDatabaseAsync()
    {
        var server = (await postgres.Value).GetConnectionString();
        // TODO Lab 19 (2): every test works in the same database, like on staging. Give each one its own: "create database" costs
        //   a few milliseconds, a new container costs seconds. A small MaxPoolSize keeps the server from running out of connections.
        return server;
    }

    public async Task<string> BrokerAsync() => (await rabbitmq.Value).GetConnectionString();
    public static string NewPrefix() => "test-";

    public async ValueTask DisposeAsync()
    {
        if (postgres.IsValueCreated) await (await postgres.Value).DisposeAsync();
        if (rabbitmq.IsValueCreated) await (await rabbitmq.Value).DisposeAsync();
    }
}

/// <summary>Listens to a queue the way a neighbour would, and keeps everything it hears.</summary>
public sealed class Ear<T> : IAsyncDisposable
{
    private readonly ConcurrentQueue<T> heard = new();
    private IAsyncDisposable? listening;

    public IReadOnlyList<T> Heard => [.. heard];

    public static async Task<Ear<T>> OnAsync(Bus bus, string queue)
    {
        var ear = new Ear<T>();
        ear.listening = await bus.ListenAsync<T>(queue, (message, _) => { ear.heard.Enqueue(message); return Task.CompletedTask; });
        return ear;
    }

    public async Task<T> HearsAsync(Func<T, bool> wanted, CancellationToken ct) =>
        (await Wait.UntilAsync(() => Task.FromResult(Heard.Where(wanted).ToList()), found => found.Count > 0, ct))[0];

    public async ValueTask DisposeAsync() { if (listening is not null) await listening.DisposeAsync(); }
}
