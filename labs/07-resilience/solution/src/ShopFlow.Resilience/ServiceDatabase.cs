using Npgsql;

namespace ShopFlow.Resilience;

public static class ServiceDatabase
{
    /// <summary>Creates the service's own database and tables when they are missing, then opens a pool. Good enough for a lab.</summary>
    public static async Task<NpgsqlDataSource> OpenAsync(string connectionString, string schemaSql)
    {
        var target = new NpgsqlConnectionStringBuilder(connectionString);
        await using (var server = NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder(connectionString) { Database = "postgres", Pooling = false }.ConnectionString))
        {
            try
            {
                await using var create = server.CreateCommand($"CREATE DATABASE \"{target.Database}\"");
                await create.ExecuteNonQueryAsync();
            }
            catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.DuplicateDatabase or PostgresErrorCodes.UniqueViolation) { }
        }

        var db = NpgsqlDataSource.Create(connectionString);
        await using var schema = db.CreateCommand(schemaSql);
        await schema.ExecuteNonQueryAsync();
        return db;
    }
}
