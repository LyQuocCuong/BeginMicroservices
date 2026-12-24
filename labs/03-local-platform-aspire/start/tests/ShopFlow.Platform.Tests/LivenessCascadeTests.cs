using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;

namespace ShopFlow.Platform.Tests;

/// <summary>
/// Break &amp; Fix. Inventory is dead. An orchestrator restarts every service whose liveness probe fails: how many is that?
/// Broken variant: "to be thorough", Catalog's liveness asks Inventory and Ordering's asks Catalog.
/// </summary>
public sealed class LivenessCascadeTests(ITestOutputHelper output)
{
    [Fact]
    public async Task With_the_standard_only_the_dead_service_is_restarted()
    {
        using var catalog = ServiceHosts.Start("catalog");
        using var ordering = ServiceHosts.Start("ordering");

        (await RestartedAsync(catalog.Client, ordering.Client)).ShouldBe(["inventory"]);
    }

    [Fact]
    public async Task When_liveness_asks_the_neighbours_one_dead_service_restarts_all_three()
    {
        using var catalog = ServiceHosts.Start("catalog", LivenessAsks(() => throw new HttpRequestException("Inventory is dead")));
        using var ordering = ServiceHosts.Start("ordering", LivenessAsks(() => catalog.Client.GetAsync(BrokenLivePath)));

        (await RestartedAsync(catalog.Client, ordering.Client, BrokenLivePath)).ShouldBe(["inventory", "catalog", "ordering"]);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private const string BrokenLivePath = "/health/broken-live";

    private async Task<List<string>> RestartedAsync(HttpClient catalog, HttpClient ordering, string livePath = "/health/live")
    {
        List<string> restarted = ["inventory"];   // dead: it does not answer its own probe
        if (!(await catalog.GetAsync(livePath, Ct)).IsSuccessStatusCode) restarted.Add("catalog");
        if (!(await ordering.GetAsync(livePath, Ct)).IsSuccessStatusCode) restarted.Add("ordering");
        output.WriteLine($"Restarted: {restarted.Count} of 3 ({string.Join(", ", restarted)})");
        return restarted;
    }

    /// <summary>What a well-meaning developer adds to a service: a liveness endpoint that calls the next service.</summary>
    private static Action<IServiceCollection> LivenessAsks(Func<Task<HttpResponseMessage>> neighbour) => services =>
    {
        services.AddHealthChecks().AddAsyncCheck("neighbour", async () =>
        {
            try { return (await neighbour()).IsSuccessStatusCode ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy(); }
            catch (HttpRequestException) { return HealthCheckResult.Unhealthy(); }
        }, ["broken-live"]);
        services.AddSingleton<Microsoft.AspNetCore.Hosting.IStartupFilter>(new BrokenLiveEndpoint());
    };

    private sealed class BrokenLiveEndpoint : Microsoft.AspNetCore.Hosting.IStartupFilter
    {
        public Action<Microsoft.AspNetCore.Builder.IApplicationBuilder> Configure(Action<Microsoft.AspNetCore.Builder.IApplicationBuilder> next) => app =>
        {
            Microsoft.AspNetCore.Builder.HealthCheckApplicationBuilderExtensions.UseHealthChecks(app, BrokenLivePath,
                new HealthCheckOptions { Predicate = check => check.Tags.Contains("broken-live") });
            next(app);
        };
    }
}
