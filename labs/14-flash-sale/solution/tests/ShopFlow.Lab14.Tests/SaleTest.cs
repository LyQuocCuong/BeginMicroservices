using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using ShopFlow.FlashSale;
using ShopFlow.FlashSale.Desks;
using ShopFlow.FlashSale.Handover;
using StackExchange.Redis;
using Testcontainers.PostgreSql;
using Testcontainers.Redis;

[assembly: AssemblyFixture(typeof(ShopFlow.Lab14.Tests.Infrastructure))]

namespace ShopFlow.Lab14.Tests;

/// <summary>One PostgreSQL and one Redis for the whole test run (needs Docker).</summary>
public sealed class Infrastructure : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();
    private readonly RedisContainer _redis = new RedisBuilder("redis:8.8.6-alpine").Build();

    public string Postgres => _postgres.GetConnectionString();
    public string Redis => _redis.GetConnectionString();

    public async ValueTask InitializeAsync() => await Task.WhenAll(_postgres.StartAsync(), _redis.StartAsync());
    public async ValueTask DisposeAsync() { await _postgres.DisposeAsync(); await _redis.DisposeAsync(); }
}

/// <summary>Every test sells its own item, so tests do not disturb each other. A "replica" is the shop without its web server and without its worker.</summary>
public abstract class SaleTest(Infrastructure infrastructure) : IAsyncLifetime
{
    private readonly string _item = $"item-{Guid.NewGuid():N}";
    private readonly List<Replica> _replicas = [];

    protected static CancellationToken Ct => TestContext.Current.CancellationToken;
    protected FakeTimeProvider Clock { get; } = new(DateTimeOffset.UtcNow);

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    protected async Task<Replica> ReplicaAsync(DeskKind desk, Action<SaleSettings>? change = null)
    {
        // A small pool: many customers at once have to share few connections, as in real life.
        var settings = new SaleSettings { Database = infrastructure.Postgres + ";Maximum Pool Size=15;Timeout=30", Redis = infrastructure.Redis, Item = _item, Desk = desk, LockWait = TimeSpan.FromSeconds(20) };
        change?.Invoke(settings);
        var replica = new Replica(settings, Clock);
        await replica.Get<SaleDatabase>().CreateAsync(Ct);
        _replicas.Add(replica);
        return replica;
    }

    /// <summary>Opens the sale and lets the customers buy at the same time, spread over the replicas.</summary>
    protected static async Task<BuyOutcome[]> RushAsync(int phones, IEnumerable<long> customers, params Replica[] replicas)
    {
        await replicas[0].Get<SaleOffice>().OpenAsync(phones, Ct);
        return await Task.WhenAll(customers.Select((customer, i) => Task.Run(() => replicas[i % replicas.Length].BuyAsync(customer), Ct)));
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var replica in _replicas) await replica.DisposeAsync();
        GC.SuppressFinalize(this);
    }
}

public sealed class Replica : IAsyncDisposable
{
    private readonly ServiceProvider _services;

    public Replica(SaleSettings settings, TimeProvider clock) => _services = new ServiceCollection().AddLogging()
        .AddSale(settings).AddSingleton(clock).AddSingleton(Stop).AddSingleton<ITrouble>(Stop).BuildServiceProvider();

    /// <summary>Stops the code of this replica at a named step.</summary>
    public StopSign Stop { get; } = new();
    public IDatabase Redis => Get<IConnectionMultiplexer>().GetDatabase();
    public SaleKeys Keys => Get<SaleKeys>();
    public OrderHandover Handover => Get<OrderHandover>();

    public T Get<T>() where T : notnull => _services.GetRequiredService<T>();
    public Task<BuyOutcome> BuyAsync(long customer) => Get<ISaleDesk>().BuyAsync(customer, TestContext.Current.CancellationToken);
    public Task OpenAsync(int phones) => Get<SaleOffice>().OpenAsync(phones, TestContext.Current.CancellationToken);
    public Task<SaleState> StateAsync() => Get<SaleOffice>().StateAsync(TestContext.Current.CancellationToken);
    public Task<ReconcileReport> ReconcileAsync() => Get<Reconciler>().RunAsync(TestContext.Current.CancellationToken);

    public ValueTask DisposeAsync() => _services.DisposeAsync();
}

/// <summary>
/// A process that stops at an exact line instead of "sometimes". Never released, it is a process that died there: for everybody else there is no difference.
/// </summary>
public sealed class StopSign : ITrouble
{
    private readonly TaskCompletionSource _arrived = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _go = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private string? _step;

    public void At(string step) => _step = step;
    /// <param name="work">The call that should get there. When it ends or fails before, so does the test.</param>
    public async Task ArrivedAsync(Task work)
    {
        await Task.WhenAny(_arrived.Task, work).WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
        if (_arrived.Task.IsCompleted) return;
        await work;
        Assert.Fail($"The code finished without passing the step '{_step}'.");
    }

    public void Go() => _go.TrySetResult();

    public Task AtAsync(string step)
    {
        if (step != _step) return Task.CompletedTask;
        _step = null;   // only the first one
        _arrived.TrySetResult();
        return _go.Task;
    }
}
