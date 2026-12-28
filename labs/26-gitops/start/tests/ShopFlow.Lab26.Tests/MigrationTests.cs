using Npgsql;
using ShopFlow.Ordering;
using Testcontainers.PostgreSql;

namespace ShopFlow.Lab26.Tests;

public sealed class Postgres : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:18.6").Build();
    private int _databases;

    public async ValueTask InitializeAsync() => await _container.StartAsync();
    public ValueTask DisposeAsync() => _container.DisposeAsync();

    public async Task<NpgsqlDataSource> EmptyDatabase()
    {
        var name = $"shop{Interlocked.Increment(ref _databases)}";
        await using (var admin = NpgsqlDataSource.Create(_container.GetConnectionString()))
        await using (var create = admin.CreateCommand($"CREATE DATABASE {name}")) await create.ExecuteNonQueryAsync();
        return NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder(_container.GetConnectionString()) { Database = name });
    }
}

/// <summary>During a release, and after a rollback, a release works on the schema of the next one.</summary>
public sealed class MigrationTests(Postgres postgres) : IClassFixture<Postgres>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly Version First = new(1, 0), Last = Migrator.All[^1];

    /// <summary>Each release together with the one that comes after it.</summary>
    public static TheoryData<string, string> Steps() => [.. Migrator.All.Zip(Migrator.All.Skip(1), (a, b) => (a.ToString(), b.ToString()))];

    [Theory, MemberData(nameof(Steps))]
    public async Task The_old_pods_go_on_while_the_new_ones_start(string before, string after)
    {
        await using var database = await postgres.EmptyDatabase();
        await Migrator.Run(database, Version.Parse(before), Ct);
        OrderStore old = OrderStore.For(Version.Parse(before), database), @new = OrderStore.For(Version.Parse(after), database);
        var early = Guid.NewGuid();
        await old.Add(early, "early", Ct);

        await Migrator.Run(database, Version.Parse(after), Ct);          // PreSync: only old pods are running

        (await old.Contact(early, Ct)).ShouldBe("early");
        Guid fromOld = Guid.NewGuid(), fromNew = Guid.NewGuid();
        await old.Add(fromOld, "from the old pod", Ct);
        await @new.Add(fromNew, "from the new pod", Ct);
        foreach (var store in new[] { old, @new })                      // the next request may reach any pod
        {
            (await store.Contact(early, Ct)).ShouldBe("early");
            (await store.Contact(fromOld, Ct)).ShouldBe("from the old pod");
            (await store.Contact(fromNew, Ct)).ShouldBe("from the new pod");
        }
    }

    [Fact]
    public async Task In_the_end_the_old_column_is_gone_and_no_contact_is_lost()
    {
        await using var database = await postgres.EmptyDatabase();
        var orders = new List<Guid>();
        foreach (var release in Migrator.All)
        {
            await Migrator.Run(database, release, Ct);
            orders.Add(Guid.NewGuid());
            await OrderStore.For(release, database).Add(orders[^1], $"customer of {release}", Ct);
        }

        var last = OrderStore.For(Last, database);
        for (var i = 0; i < orders.Count; i++) (await last.Contact(orders[i], Ct)).ShouldBe($"customer of {Migrator.All[i]}");
        await using var columns = database.CreateCommand("SELECT string_agg(column_name, ',' ORDER BY column_name) FROM information_schema.columns WHERE table_name = 'orders'");
        (await columns.ExecuteScalarAsync(Ct)).ShouldBe("contact,created_at,id");
        Migrator.All.Count.ShouldBeGreaterThan(2, "one step cannot do it without breaking the pods of the release before");
    }

    [Fact]
    public async Task Two_jobs_at_once_apply_every_migration_once()
    {
        await using var database = await postgres.EmptyDatabase();
        var applied = await Task.WhenAll(Migrator.Run(database, First, Ct), Migrator.Run(database, First, Ct));
        applied.Sum(a => a.Count).ShouldBe(1);
    }

    [Fact]
    public async Task A_migration_does_not_hold_up_the_shop_while_it_waits_for_a_lock()
    {
        await using var database = await postgres.EmptyDatabase();
        await Migrator.Run(database, First, Ct);
        await using var report = await database.OpenConnectionAsync(Ct);
        await using var transaction = await report.BeginTransactionAsync(Ct);
        await using (var read = new NpgsqlCommand("SELECT count(*) FROM orders", report, transaction)) await read.ExecuteScalarAsync(Ct);   // a long report

        var error = await Should.ThrowAsync<PostgresException>(() => Migrator.Run(database, new(2, 0), Ct));
        error.SqlState.ShouldBe(PostgresErrorCodes.LockNotAvailable);

        await transaction.RollbackAsync(Ct);
        (await Migrator.Run(database, new(2, 0), Ct)).ShouldBe([new(2, 0)]);    // the job tries again
    }
}
