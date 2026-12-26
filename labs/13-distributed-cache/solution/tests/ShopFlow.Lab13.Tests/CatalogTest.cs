using System.Diagnostics;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Internal;
using Microsoft.Extensions.Time.Testing;
using ShopFlow.Catalog;
using ShopFlow.Catalog.Caching;
using ShopFlow.Load;
using StackExchange.Redis;
using Testcontainers.PostgreSql;
using Testcontainers.Redis;

[assembly: AssemblyFixture(typeof(ShopFlow.Lab13.Tests.Infrastructure))]

namespace ShopFlow.Lab13.Tests;

/// <summary>One PostgreSQL and one Redis for the whole test run (needs Docker).</summary>
public sealed class Infrastructure : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();
    private readonly RedisContainer _redis = new RedisBuilder("redis:8.8.6-alpine").Build();

    public string Postgres => _postgres.GetConnectionString();
    public string Redis => _redis.GetConnectionString().Replace("localhost", "127.0.0.1");

    public async ValueTask InitializeAsync() => await Task.WhenAll(_postgres.StartAsync(), _redis.StartAsync());
    public async ValueTask DisposeAsync() { await _postgres.DisposeAsync(); await _redis.DisposeAsync(); }
}

/// <summary>One database and one Redis for everybody: never two tests at a time.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class OneAtATime { public const string Name = "one at a time"; }

/// <summary>
/// 60 products, an empty Redis and a clock that only moves when a test says so. All replicas of a test share the clock, PostgreSQL and
/// Redis, but each has its own memory, like real processes.
/// </summary>
[Collection(OneAtATime.Name)]
public abstract class CatalogTest(Infrastructure infrastructure) : IAsyncLifetime
{
    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Moves by a millisecond on every reading: HybridCache compares the time of an entry with the time of an invalidation.</summary>
    protected FakeTimeProvider Clock { get; } = new(DateTimeOffset.UtcNow) { AutoAdvanceAmount = TimeSpan.FromMilliseconds(1) };

    /// <summary>The replicas reach Redis through this proxy, so a test can cut the connection.</summary>
    protected SlowProxy Proxy { get; } = new(0, infrastructure.Redis);

    private readonly List<Replica> _replicas = [];

    public async ValueTask InitializeAsync()
    {
        await using (var redis = await ConnectionMultiplexer.ConnectAsync(infrastructure.Redis + ",allowAdmin=true"))
            await redis.GetServers()[0].FlushDatabaseAsync();
        await using var services = new ServiceCollection().AddLogging()
            .AddCatalog(new CatalogSettings { Database = infrastructure.Postgres, Level = 0 }).BuildServiceProvider();
        await services.GetRequiredService<CatalogDatabase>().ResetAsync(products: 60, oldOrders: 100, Ct);
    }

    protected async Task<Replica> ReplicaAsync(int level, Action<CatalogSettings>? change = null)
    {
        var settings = new CatalogSettings { Database = infrastructure.Postgres, Redis = Proxy.Address, Level = level };
        change?.Invoke(settings);
        var replica = await Replica.StartAsync(settings, Clock);
        _replicas.Add(replica);
        return replica;
    }

    protected async Task<Replica[]> ReplicasAsync(int count, int level, Action<CatalogSettings>? change = null)
    {
        var replicas = new Replica[count];
        for (var i = 0; i < count; i++) replicas[i] = await ReplicaAsync(level, change);
        return replicas;
    }

    /// <summary>For things that happen on another thread. Fails after 10 seconds; it does not wait longer than needed.</summary>
    protected static async Task EventuallyAsync(Func<Task<bool>> condition, string what)
    {
        for (var clock = Stopwatch.StartNew(); clock.Elapsed < TimeSpan.FromSeconds(10); await Task.Delay(10, Ct))
            if (await condition()) return;
        Assert.Fail($"Never happened: {what}");
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var replica in _replicas) await replica.DisposeAsync();
        await Proxy.DisposeAsync();
    }
}

/// <summary>The Catalog service without its web server.</summary>
public sealed class Replica : IAsyncDisposable
{
    private readonly ServiceProvider _services;

    private Replica(ServiceProvider services) => _services = services;

    public IPageCache Cache => _services.GetRequiredService<IPageCache>();
    public Storefront Store => _services.GetRequiredService<Storefront>();
    public Checkout Checkout => _services.GetRequiredService<Checkout>();
    public PriceChanges Prices => _services.GetRequiredService<PriceChanges>();
    public CatalogDatabase Database => _services.GetRequiredService<CatalogDatabase>();
    public CatalogMetrics Metrics => _services.GetRequiredService<CatalogMetrics>();
    public DatabaseGate Gate => _services.GetRequiredService<DatabaseGate>();
    public long PageQueries => Metrics.Total("page_queries");

    public static async Task<Replica> StartAsync(CatalogSettings settings, FakeTimeProvider clock)
    {
        var services = new ServiceCollection().AddLogging();
        services.AddSingleton<TimeProvider>(clock);
        services.AddMemoryCache(options => options.Clock = new MemoryClock(clock));   // the L1 of HybridCache
        var provider = services.AddCatalog(settings).BuildServiceProvider();
        foreach (var hosted in provider.GetServices<IHostedService>()) await hosted.StartAsync(CancellationToken.None);
        return new Replica(provider);
    }

    public async Task<decimal> PriceAsync(int product) => (await Store.GetProductAsync(product, TestContext.Current.CancellationToken))!.Price;

    public Task<bool> IsInRedisAsync(string key) => _services.GetRequiredService<IConnectionMultiplexer>().GetDatabase().KeyExistsAsync("catalog:" + key);
    public Task DeleteFromRedisAsync(string key) => _services.GetRequiredService<IConnectionMultiplexer>().GetDatabase().KeyDeleteAsync("catalog:" + key);

    public ValueTask DisposeAsync() => _services.DisposeAsync();

    private sealed class MemoryClock(TimeProvider clock) : ISystemClock { public DateTimeOffset UtcNow => clock.GetUtcNow(); }
}

/// <summary>A slow query under the control of the test: it counts who arrives and lets them go when told.</summary>
public sealed class Query<T>(Func<T?> result) where T : class
{
    private readonly TaskCompletionSource _open = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _started;

    public int Started => Volatile.Read(ref _started);
    public void Finish() => _open.TrySetResult();

    public async Task<T?> RunAsync(CancellationToken ct)
    {
        Interlocked.Increment(ref _started);
        await _open.Task.WaitAsync(ct);
        return result();
    }
}
