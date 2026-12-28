using Npgsql;
using ShopFlow.Database;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(ShopFlow.Lab28.Tests.ShopDatabase))]

namespace ShopFlow.Lab28.Tests;

/// <summary>A real PostgreSQL with database/init.sql. It plays OpenBao: it runs the SQL files of openbao/ as the user "openbao".</summary>
public sealed class ShopDatabase : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:18.6").WithDatabase("shop").Build();

    public string Address => $"Host={_container.Hostname};Port={_container.GetMappedPublicPort(5432)};Database=shop";

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        await Admin(Lab.File("database/init.sql"));
    }

    public ValueTask DisposeAsync() => _container.DisposeAsync();

    public Task<object?> Admin(string sql) => Run(_container.GetConnectionString(), sql);
    public Task<object?> As(Account account, string sql) => Run(Login(account) + ";Pooling=false", sql);
    public string Login(Account account) => $"{Address};Username={account.Username};Password={account.Password}";

    public async Task<Account> Create(string service)
    {
        var account = new Account($"v-{service}-{Guid.NewGuid():N}"[..40], Guid.NewGuid().ToString("N"));
        await OpenBao($"create-{service}.sql", account);
        return account;
    }

    public Task Drop(Account account) => OpenBao("drop-account.sql", account);

    private async Task OpenBao(string file, Account account)
    {
        var sql = Lab.File("openbao/" + file).Replace("{{name}}", account.Username).Replace("{{password}}", account.Password)
            .Replace("{{expiration}}", DateTime.UtcNow.AddMinutes(2).ToString("yyyy-MM-dd HH:mm:ss+00"));
        // One statement after the other, all of them in one transaction, as OpenBao does it.
        await using var connection = new NpgsqlConnection($"{Address};Username=openbao;Password=only-until-the-first-rotation");
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        foreach (var statement in sql.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            await using var command = new NpgsqlCommand(statement, connection, transaction);
            await command.ExecuteNonQueryAsync();
        }
        await transaction.CommitAsync();
    }

    private static async Task<object?> Run(string login, string sql)
    {
        await using var connection = new NpgsqlConnection(login);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteScalarAsync();
    }
}
