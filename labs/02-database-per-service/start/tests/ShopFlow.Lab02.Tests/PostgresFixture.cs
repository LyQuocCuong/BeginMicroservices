using Npgsql;
using ShopFlow.Shop;
using ShopFlow.Shop.Migration;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(ShopFlow.Lab02.Tests.PostgresFixture))]

namespace ShopFlow.Lab02.Tests;

/// <summary>One PostgreSQL server for the whole test run (needs Docker).</summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17-alpine").WithDatabase("shopflow").Build();

    public string Server => new NpgsqlConnectionStringBuilder(_container.GetConnectionString()) { Database = null }.ConnectionString;

    public async ValueTask InitializeAsync() => await _container.StartAsync();
    public ValueTask DisposeAsync() => _container.DisposeAsync();
}

/// <summary>Tests share one server and each of them resets the same databases: never two at a time.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class OneAtATime { public const string Name = "one at a time"; }

/// <summary>40 products and 100 orders in the shared database, nothing in the new one.</summary>
public abstract class ShopTest(PostgresFixture postgres) : IAsyncLifetime
{
    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    protected string Server { get; } = postgres.Server;
    protected Databases Databases { get; } = new(postgres.Server);
    protected StockStore Old => new(Databases.Old);
    protected StockStore New => new(Databases.New);
    protected Inventory Inventory => _inventory ??= Inventory.Create(Databases);
    protected Orders Orders => new(Databases.Old, Inventory);
    protected Migrator Migrator => Migrator.Create(Databases);

    private Inventory? _inventory;

    public async ValueTask InitializeAsync() => await Databases.ResetAsync(skus: 40, orders: 100, Ct);
    public ValueTask DisposeAsync() => Databases.DisposeAsync();

    protected Task<BackfillResult> BackfillAsync(Func<Task>? betweenReadAndWrite = null) =>
        Migrator.BackfillAsync(batchSize: 7, TimeSpan.Zero, Ct, betweenReadAndWrite);

    /// <summary>Walks the phases to <paramref name="phase"/> the way the migration does.</summary>
    protected async Task MoveToAsync(Phase phase)
    {
        for (var next = Phase.DualWrite; next <= phase; next++)
        {
            if (next == Phase.ReadNew) await BackfillAsync();
            var result = await Migrator.SwitchAsync(next, force: false, Ct);
            result.Switched.ShouldBeTrue(result.Refused);
        }
    }

    protected Task<ReserveOutcome> OrderAsync(string sku = "SKU-000001", int quantity = 1, Guid? id = null) =>
        Orders.PlaceAsync(new PlaceOrder(id ?? Guid.NewGuid(), sku, quantity), Ct);
}
