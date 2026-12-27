using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using ShopFlow.Ordering;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(ShopFlow.Lab21.Tests.Database))]

namespace ShopFlow.Lab21.Tests;

/// <summary>One server for the whole run, started when the first test asks. Every test gets a database of its own.</summary>
public sealed class Database : IAsyncDisposable
{
    private readonly Lazy<Task<PostgreSqlContainer>> _server = new(async () =>
    {
        var container = new PostgreSqlBuilder("postgres:17-alpine").WithCommand("-c", "fsync=off").Build();
        await container.StartAsync();
        return container;
    });

    public async Task<string> NewAsync()
    {
        var server = (await _server.Value).GetConnectionString();
        var name = $"test_{Guid.NewGuid():N}";
        await using var connection = new NpgsqlConnection(server);
        await connection.OpenAsync();
        await using var create = new NpgsqlCommand($"create database {name}", connection);
        await create.ExecuteNonQueryAsync();
        return new NpgsqlConnectionStringBuilder(server) { Database = name, MaxPoolSize = 10 }.ConnectionString;
    }

    public async ValueTask DisposeAsync() { if (_server.IsValueCreated) await (await _server.Value).DisposeAsync(); }
}

/// <summary>The real Ordering. The clock is ours, the workers stand still, and the metrics are read the way Prometheus gets them.</summary>
public sealed class OrderingHost(string database) : WebApplicationFactory<OrderingApp>
{
    /// <summary>OpenTelemetry listens to every meter called "ShopFlow" in the process, also to that of another host. So never two at once.</summary>
    public const string OneAtATime = "ordering";

    private readonly ConcurrentDictionary<string, long> _exported = [];
    public FakeTimeProvider Clock { get; } = new(DateTimeOffset.UtcNow);
    public Faults Faults => Services.GetRequiredService<Faults>();
    public OrderBook Orders => Services.GetRequiredService<OrderBook>();
    public ConfirmationJudge Judge => Services.GetRequiredService<ConfirmationJudge>();

    protected override void ConfigureWebHost(IWebHostBuilder host) => host
        .UseSetting("ConnectionStrings:database", database)
        .UseSetting("Prometheus:Url", "http://localhost:1").UseSetting("OTEL_EXPORTER_OTLP_TIMEOUT", "200")
        .UseSetting("Logging:LogLevel:Default", "None").UseSetting("Logging:LogLevel:ShopFlow", "None")
        .ConfigureTestServices(services =>
        {
            services.RemoveAll<IHostedService>();
            services.Replace(ServiceDescriptor.Singleton<TimeProvider>(Clock));
            services.ConfigureOpenTelemetryMeterProvider(m => m.AddReader(new BaseExportingMetricReader(new Exported(_exported))));
        });

    /// <summary>The value of one series as it was sent, or null when there is no such series.</summary>
    public long? Sent(string slo, string result)
    {
        Services.GetRequiredService<MeterProvider>().ForceFlush();
        return _exported.TryGetValue($"{slo}/{result}", out var value) ? value : null;
    }

    public async Task<HttpStatusCode> CheckoutAsync(string sku = "TEA-01")
    {
        using var response = await CreateClient().PostAsJsonAsync("/checkout", new PlaceOrder(sku, 1), TestContext.Current.CancellationToken);
        return response.StatusCode;
    }

    private sealed class Exported(ConcurrentDictionary<string, long> into) : BaseExporter<Metric>
    {
        public override ExportResult Export(in Batch<Metric> batch)
        {
            foreach (var metric in batch)
                foreach (ref readonly var point in metric.GetMetricPoints())
                {
                    var tags = new Dictionary<string, object?>();
                    foreach (var tag in point.Tags) tags[tag.Key] = tag.Value;
                    into[$"{tags["slo"]}/{tags["result"]}"] = point.GetSumLong();
                }
            return ExportResult.Success;
        }
    }
}

/// <summary>A tool of Prometheus or Alertmanager with our files next to it.</summary>
public sealed class Tool(string image, string file) : IAsyncDisposable
{
    private readonly IContainer _container = new ContainerBuilder(image).WithEntrypoint("sleep").WithCommand("600")
        .WithResourceMapping(File.ReadAllBytes(Lab.File(file)), FilePath.Of($"/tmp/{Path.GetFileName(file)}")).Build();
    private readonly SemaphoreSlim _one = new(1);
    private bool _started;

    public async Task<string> RunAsync(string? input, params string[] command)
    {
        await _one.WaitAsync();
        try
        {
            if (!_started) await _container.StartAsync();
            _started = true;
        }
        finally { _one.Release(); }
        if (input is not null) await _container.CopyAsync(System.Text.Encoding.UTF8.GetBytes(input), command[^1]);
        var result = await _container.ExecAsync(command);
        return result.ExitCode == 0 ? result.Stdout : throw new InvalidOperationException($"{result.Stdout}{result.Stderr}");
    }

    public ValueTask DisposeAsync() => _container.DisposeAsync();
}

public static class Lab
{
    public static string File(string path) => Path.Combine(AppContext.BaseDirectory, path);
}
