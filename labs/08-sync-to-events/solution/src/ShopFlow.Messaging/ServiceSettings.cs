using System.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace ShopFlow.Messaging;

/// <summary>Where a service finds its database, the broker and its parent process. Defaults = docker-compose.yml of the lab.</summary>
public sealed record ServiceSettings
{
    public string PostgresServer { get; init; } = "Host=localhost;Port=20832;Username=shopflow;Password=shopflow_dev";
    public string Rabbit { get; init; } = "amqp://shopflow:shopflow_dev@localhost:20872";
    /// <summary>Added to the database names, so that every test gets databases of its own.</summary>
    public string DatabaseSuffix { get; init; } = "";
    /// <summary>The load tool starts the services as child processes; they leave when it leaves.</summary>
    public int? ParentPid { get; init; }

    public static ServiceSettings From(IConfiguration configuration) =>
        configuration.GetSection("Lab").Get<ServiceSettings>() ?? new ServiceSettings();
}

public static class ServiceDatabase
{
    /// <summary>Each service owns ONE database (Lab 02). Creates it and its tables when they are missing.</summary>
    public static async Task<NpgsqlDataSource> OpenAsync(ServiceSettings settings, string service, string tables)
    {
        var name = $"{service}{settings.DatabaseSuffix}";
        await using (var server = NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder(settings.PostgresServer) { Database = "postgres", Pooling = false }.ConnectionString))
        {
            try { await server.ExecuteAsync($"CREATE DATABASE \"{name}\""); }
            catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.DuplicateDatabase or PostgresErrorCodes.UniqueViolation) { }
        }
        var db = NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder(settings.PostgresServer) { Database = name, MaxPoolSize = 40 }.ConnectionString);
        await db.ExecuteAsync(tables);
        return db;
    }

    public static async Task<int> ExecuteAsync(this NpgsqlDataSource db, string sql, params object[] values)
    {
        await using var command = db.CreateCommand(sql);
        foreach (var value in values) command.Parameters.Add(new() { Value = value });
        return await command.ExecuteNonQueryAsync();
    }

    public static async Task<T?> ScalarAsync<T>(this NpgsqlDataSource db, string sql, params object[] values)
    {
        await using var command = db.CreateCommand(sql);
        foreach (var value in values) command.Parameters.Add(new() { Value = value });
        return await command.ExecuteScalarAsync() is T result ? result : default;
    }

    public static NpgsqlCommand Command(this NpgsqlTransaction tx, string sql, params object[] values)
    {
        var command = new NpgsqlCommand(sql, tx.Connection, tx);
        foreach (var value in values) command.Parameters.Add(new() { Value = value });
        return command;
    }
}

/// <summary>Stops this service when the process that started it is gone (also after a hard kill).</summary>
public sealed class StopWithParent(ServiceSettings settings, IHostApplicationLifetime lifetime) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (settings.ParentPid is not { } pid) return;
        try { using var parent = Process.GetProcessById(pid); await parent.WaitForExitAsync(ct); }
        catch (ArgumentException) { }
        lifetime.StopApplication();
    }
}
