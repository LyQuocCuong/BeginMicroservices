using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace ShopFlow.ServiceDefaults;

/// <summary>Opt-in, because not every service has a database. The connection string is always called "database".</summary>
public static class ServiceDatabaseExtensions
{
    public const string ConnectionName = "database";

    /// <summary>
    /// Npgsql opens up to 100 connections per pool if nobody says otherwise, and a service with events has two pools: its own and the one
    /// of Wolverine. Five services would then be allowed 1,000 on a server that has 300, and one that is slow could take them from all
    /// the others. 5 x 2 x 25 fits, with room for an administrator. More replicas: do the sum again (Lab 22).
    /// </summary>
    public const int DefaultPoolSize = 25;

    public static TBuilder AddServiceDatabase<TBuilder>(this TBuilder builder, string schemaSql) where TBuilder : IHostApplicationBuilder
    {
        builder.Services.AddSingleton(NpgsqlDataSource.Create(DatabaseConnection(builder.Configuration, "requests")));
        builder.Services.AddSingleton<SchemaState>();
        builder.Services.AddHostedService(services => ActivatorUtilities.CreateInstance<SchemaInitializer>(services, schemaSql));
        builder.Services.AddHealthChecks().AddCheck<DatabaseReadyCheck>(ConnectionName, tags: [ServiceDefaultsExtensions.ReadyTag]);
        return builder;
    }

    /// <summary>For everybody in the service who makes a pool of his own. A size in the connection string wins.</summary>
    /// <param name="pool">What this pool is for. PostgreSQL shows it in pg_stat_activity, and without it two pools of one service are one line in the metrics.</param>
    public static string DatabaseConnection(IConfiguration configuration, string pool)
    {
        var connection = new NpgsqlConnectionStringBuilder(configuration.GetConnectionString(ConnectionName) ?? throw new InvalidOperationException(
            $"ConnectionStrings:{ConnectionName} is not configured. Start the system with the AppHost, or set ConnectionStrings__{ConnectionName}."));
        // Not ContainsKey: for Npgsql that means "is there such a setting", and the answer is always yes.
        if (!connection.Keys.Contains("Maximum Pool Size")) connection.MaxPoolSize = DefaultPoolSize;
        connection.ApplicationName = pool;
        return connection.ConnectionString;
    }
}

internal sealed class SchemaState
{
    public volatile bool Ready;
}

/// <summary>
/// Creates the tables in the background and keeps trying. A service whose database is late starts, stays alive and
/// reports "not ready"; it does not crash in a loop. (Real migrations in a pipeline: Lab 26.)
/// All pods of a service start together, and CREATE TABLE IF NOT EXISTS fails when two of them look at the same moment. So they queue up
/// for a lock, which PostgreSQL takes back by itself at the end of the command.
/// </summary>
internal sealed class SchemaInitializer(NpgsqlDataSource db, SchemaState state, string schemaSql, ILogger<SchemaInitializer> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var command = db.CreateCommand($"SELECT pg_advisory_xact_lock(4101); {schemaSql}");
                await command.ExecuteNonQueryAsync(stoppingToken);
                state.Ready = true;
                logger.LogInformation("Database schema is ready");
                return;
            }
            catch (Exception ex) when (ex is NpgsqlException or TimeoutException)
            {
                logger.LogWarning("Database is not reachable yet: {Reason}", ex.Message);
                await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
            }
        }
    }
}

internal sealed class DatabaseReadyCheck(NpgsqlDataSource db, SchemaState state) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        if (!state.Ready) return HealthCheckResult.Unhealthy("The schema has not been created yet");
        try
        {
            await using var command = db.CreateCommand("SELECT 1");
            await command.ExecuteScalarAsync(ct);
            return HealthCheckResult.Healthy();
        }
        catch (Exception ex) when (ex is NpgsqlException or TimeoutException)
        {
            return HealthCheckResult.Unhealthy("The database does not answer", ex);
        }
    }
}
