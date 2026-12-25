using Npgsql;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(ShopFlow.Lab07.Tests.PostgresFixture))]

namespace ShopFlow.Lab07.Tests;

/// <summary>
/// One PostgreSQL server for the whole test run, started by the first test that needs it: the tests of the budget and of the
/// pipeline run without Docker. Every test gets its own databases.
/// </summary>
public sealed class PostgresFixture : IAsyncDisposable
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17-alpine").WithCommand("-c", "max_connections=300").Build();
    private readonly Lazy<Task> _started;

    public PostgresFixture() => _started = new(() => _container.StartAsync());

    public async Task<string> NewDatabaseAsync(string name, int poolSize = 10, int waitSeconds = 15)
    {
        await _started.Value;
        return new NpgsqlConnectionStringBuilder(_container.GetConnectionString())
        {
            Database = $"{name}_{Guid.NewGuid():N}", MaxPoolSize = poolSize, Timeout = waitSeconds,   // how long a caller waits for a free connection
        }.ConnectionString;
    }

    public ValueTask DisposeAsync() => _container.DisposeAsync();
}
