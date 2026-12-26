using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;
using ShopFlow.ServiceDefaults;

namespace ShopFlow.Messaging;

/// <summary>
/// Wolverine needs its database and the broker the moment it starts, and ends the process when they are missing. The ShopFlow
/// standard says: a service whose dependency is late starts, stays alive and reports "not ready". So Wolverine's own hosted
/// services are taken out of the normal start and run here, once both answer.
/// </summary>
internal sealed class MessagingStartup(
    IServiceProvider services, IReadOnlyList<ServiceDescriptor> postponed, RabbitAndDatabase needs,
    IHostApplicationLifetime lifetime, ILogger<MessagingStartup> log) : BackgroundService, IHealthCheck
{
    private readonly List<IHostedService> _running = [];
    private volatile bool _ready;

    public bool Ready => _ready;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!await AllAnswerAsync(stoppingToken)) await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
        try
        {
            foreach (var descriptor in postponed)
            {
                var service = Create(descriptor);
                _running.Add(service);
                await service.StartAsync(stoppingToken);
            }
            _ready = true;
            log.LogInformation("Messaging is ready");
        }
        catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
        {
            // Half started is a state nobody can repair from the inside: let the orchestrator start a fresh process.
            log.LogCritical(ex, "Messaging could not start");
            Environment.ExitCode = 1;
            lifetime.StopApplication();
        }
    }

    /// <summary>Runs after Kestrel has finished its requests: they may still publish. Handlers get the time to finish.</summary>
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        foreach (var service in Enumerable.Reverse(_running)) await service.StopAsync(cancellationToken);
    }

    /// <summary>"Has started once", not "RabbitMQ answers now": the outbox takes orders while the broker is away.</summary>
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default) =>
        Task.FromResult(_ready ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy("Messaging has not started yet"));

    private async Task<bool> AllAnswerAsync(CancellationToken ct)
    {
        try
        {
            if (needs.Database is not null)
            {
                await using var postgres = new NpgsqlConnection(needs.Database);
                await postgres.OpenAsync(ct);
            }
            await using var broker = await new ConnectionFactory { Uri = needs.Rabbit }.CreateConnectionAsync(ct);
            return true;
        }
        catch (Exception ex) when (ex is NpgsqlException or TimeoutException or BrokerUnreachableException)
        {
            log.LogWarning("Messaging waits for what it needs: {Reason}", ex.Message);
            return false;
        }
    }

    private IHostedService Create(ServiceDescriptor descriptor) => (IHostedService)(
        descriptor.ImplementationInstance
        ?? descriptor.ImplementationFactory?.Invoke(services)
        ?? ActivatorUtilities.CreateInstance(services, descriptor.ImplementationType!));
}

/// <param name="Database">Null: this service has none.</param>
internal sealed record RabbitAndDatabase(Uri Rabbit, string? Database);

internal static class MessagingStartupExtensions
{
    /// <summary>Takes every hosted service registered at or after position <paramref name="from"/> out of the normal start.</summary>
    public static void StartLater(this IServiceCollection services, int from, string? database, Uri rabbit)
    {
        var postponed = services.Skip(from).Where(d => d.ServiceType == typeof(IHostedService)).ToList();
        if (postponed.Count == 0) throw new InvalidOperationException("Wolverine registered no hosted service: did its registration change?");
        foreach (var descriptor in postponed) services.Remove(descriptor);

        services.AddSingleton(provider => ActivatorUtilities.CreateInstance<MessagingStartup>(provider, postponed, new RabbitAndDatabase(rabbit, database)));
        services.AddHostedService(provider => provider.GetRequiredService<MessagingStartup>());
        services.AddHealthChecks().Add(new HealthCheckRegistration(
            "messaging", provider => provider.GetRequiredService<MessagingStartup>(), HealthStatus.Unhealthy, [ServiceDefaultsExtensions.ReadyTag]));
    }
}
