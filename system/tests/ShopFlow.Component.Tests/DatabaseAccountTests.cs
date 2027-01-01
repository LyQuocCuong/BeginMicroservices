using Npgsql;
using Testcontainers.PostgreSql;

namespace ShopFlow.Component.Tests;

/// <summary>The scripts of system/database on an empty server, as in the AppHost and in the cluster (Lab 28).</summary>
public sealed class DatabaseAccountTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine")
        .WithResourceMapping(new DirectoryInfo(Path.Combine(AppContext.BaseDirectory, "database")), "/docker-entrypoint-initdb.d/").Build();

    public async ValueTask InitializeAsync() => await _postgres.StartAsync();
    public async ValueTask DisposeAsync() => await _postgres.DisposeAsync();

    private NpgsqlDataSource As(string account, string database) => NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder(_postgres.GetConnectionString())
        { Username = account, Password = $"{account[..^2]}-dev-secret", Database = database, MaxPoolSize = 1 });

    private static async Task<object?> Run(NpgsqlDataSource db, string sql)
    {
        await using var command = db.CreateCommand(sql);
        return await command.ExecuteScalarAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task An_account_opens_its_own_database_and_no_other()
    {
        string[] services = ["catalog", "inventory", "ordering", "payment", "notification"];
        foreach (var service in services)
        {
            await using var own = As($"{service}_a", service);
            await Run(own, "CREATE TABLE mine (id int)");
            foreach (var other in services.Except([service]).Append("postgres"))
            {
                await using var foreign = As($"{service}_a", other);
                (await Should.ThrowAsync<PostgresException>(() => Run(foreign, "SELECT 1"))).SqlState.ShouldBe(PostgresErrorCodes.InsufficientPrivilege);
            }
        }
    }

    /// <summary>During a rotation old and new pods work side by side, and afterwards the new ones must be able to change every table.</summary>
    [Fact]
    public async Task The_second_account_owns_whatever_the_first_one_has_created()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var admin = NpgsqlDataSource.Create(_postgres.GetConnectionString());
        await Run(admin, "ALTER ROLE ordering_b LOGIN PASSWORD 'ordering-dev-secret'");

        await using var first = As("ordering_a", "ordering");
        await Run(first, "CREATE TABLE early (id int)");
        await Run(first, "CREATE TABLE late (id int)");        // on a connection that has been in the pool: Npgsql has reset it
        await using var second = As("ordering_b", "ordering");
        foreach (var table in (string[])["early", "late"])
        {
            await Run(second, $"INSERT INTO {table} VALUES (1)");
            await Run(second, $"ALTER TABLE {table} ADD COLUMN more int");
        }

        await Run(admin, "ALTER ROLE ordering_a NOLOGIN PASSWORD NULL");
        await Run(first, "SELECT 1");                          // who is inside stays inside ...
        await using var again = As("ordering_a", "ordering");
        await Should.ThrowAsync<PostgresException>(async () => await again.OpenConnectionAsync(ct));      // ... and nobody else comes in
    }
}
