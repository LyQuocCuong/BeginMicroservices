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

    public static TBuilder AddServiceDatabase<TBuilder>(this TBuilder builder, string schemaSql) where TBuilder : IHostApplicationBuilder
    {
        var connectionString = builder.Configuration.GetConnectionString(ConnectionName)
            ?? throw new InvalidOperationException(
                $"ConnectionStrings:{ConnectionName} is not configured. Start the system with the AppHost, or set ConnectionStrings__{ConnectionName}.");

        builder.Services.AddSingleton(NpgsqlDataSource.Create(connectionString));
        builder.Services.AddSingleton<SchemaState>();
        builder.Services.AddHostedService(services => ActivatorUtilities.CreateInstance<SchemaInitializer>(services, schemaSql));
        builder.Services.AddHealthChecks().AddCheck<DatabaseReadyCheck>(ConnectionName, tags: [ServiceDefaultsExtensions.ReadyTag]);
        return builder;
    }
}

internal sealed class SchemaState
{
    public volatile bool Ready;
}

/// <summary>
/// Creates the tables in the background and keeps trying. A service whose database is late starts, stays alive and
/// reports "not ready"; it does not crash in a loop. (Real migrations in a pipeline: Lab 26.)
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
                await using var command = db.CreateCommand(schemaSql);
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
