using System.Diagnostics;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ShopFlow.ServiceDefaults.Identity;

namespace ShopFlow.ServiceDefaults;

/// <summary>
/// A new process is slow once: it compiles, fetches the keys of Keycloak and opens its first connections. When a whole node moves, that
/// took more than three seconds, and the first customers of every new pod paid for it with a 503. Now the service does this work itself,
/// BEFORE it says "ready". It is an offer, not a condition: a neighbour that is down must not keep us from starting, so an error is
/// ignored and after <see cref="Limit"/> we are ready anyway.
/// </summary>
public static class WarmUp
{
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    /// <param name="work">What the first customer would otherwise wait for. It must not change anything.</param>
    public static void AddWarmUp(this IHostApplicationBuilder builder, Func<IServiceProvider, CancellationToken, Task> work) =>
        builder.Services.AddSingleton(new WarmUpStep(work));

    /// <summary>The same, as a request to ourselves over the network: then the whole way in is warm, from Kestrel to the answer.</summary>
    /// <param name="path">For everybody (no token), and it must not change anything. The answer does not matter, 404 is fine.</param>
    public static void AddWarmUpRequest(this IHostApplicationBuilder builder, string path) => builder.AddWarmUp(async (services, ct) =>
    {
        var address = services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses.FirstOrDefault()
            ?? throw new InvalidOperationException("this process does not listen on a port");
        using var http = new HttpClient();
        using var _ = await http.GetAsync(new Uri(new Uri(address.Replace("[::]", "127.0.0.1").Replace("+", "127.0.0.1").Replace("*", "127.0.0.1")), path), ct);
    });

    internal static void AddWarmUpRunner(this IHostApplicationBuilder builder)
    {
        builder.Services.AddSingleton<WarmUpRunner>().AddHostedService(services => services.GetRequiredService<WarmUpRunner>());
        builder.Services.AddHealthChecks().Add(new HealthCheckRegistration(
            "warm-up", services => services.GetRequiredService<WarmUpRunner>(), HealthStatus.Unhealthy, [ServiceDefaultsExtensions.ReadyTag]));
    }
}

public sealed record WarmUpStep(Func<IServiceProvider, CancellationToken, Task> Work);

internal sealed class WarmUpRunner(IServiceProvider services, IEnumerable<WarmUpStep> steps, IHostApplicationLifetime lifetime, ILogger<WarmUpRunner> log) : BackgroundService, IHealthCheck
{
    private const int Attempts = 3;      // the neighbour may be as new as we are
    private volatile bool _done;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var listening = new TaskCompletionSource();
        await using var _ = lifetime.ApplicationStarted.Register(listening.SetResult);
        await listening.Task.WaitAsync(stoppingToken);

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        limit.CancelAfter(WarmUp.Limit);
        var started = Stopwatch.GetTimestamp();
        await Task.WhenAll(steps.Select(step => step.Work).Append(KeysAsync).Select(work => TryAsync(work, limit.Token)));
        stoppingToken.ThrowIfCancellationRequested();
        _done = true;
        log.LogInformation("Warm after {ElapsedMs} ms", (int)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
    }

    private async Task TryAsync(Func<IServiceProvider, CancellationToken, Task> work, CancellationToken limit)
    {
        for (var attempt = 1; attempt <= Attempts && !limit.IsCancellationRequested; attempt++)
        {
            try
            {
                await using var scope = services.CreateAsyncScope();
                await work(scope.ServiceProvider, limit).WaitAsync(limit);
                return;
            }
            catch (Exception ex)      // whatever it is: the first customer will see it too, and gets a proper answer then
            {
                log.LogInformation("Warm-up, attempt {Attempt}: {Reason}", attempt, ex.Message);
            }
        }
    }

    /// <summary>The public keys of Keycloak: without them the first token cannot be checked.</summary>
    private static async Task KeysAsync(IServiceProvider services, CancellationToken ct)
    {
        if (services.GetService<ServiceIdentity>() is null) return;
        var options = services.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get(JwtBearerDefaults.AuthenticationScheme);
        await options.ConfigurationManager!.GetConfigurationAsync(ct);
    }

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default) =>
        Task.FromResult(_done ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy("Still warming up"));
}
