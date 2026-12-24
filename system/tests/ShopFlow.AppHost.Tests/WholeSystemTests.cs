using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;

namespace ShopFlow.AppHost.Tests;

/// <summary>
/// The real AppHost: a PostgreSQL container and three processes. Few tests, because they are slow; they prove the WIRING
/// (connection strings, names, health checks) that no other test can see.
/// </summary>
[Trait("Category", "Integration")]
public sealed class WholeSystemTests : IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly TimeSpan StartTimeout = TimeSpan.FromMinutes(4);
    private static readonly string[] Services = ["catalog", "inventory", "ordering"];
    private DistributedApplication _app = null!;

    public async ValueTask InitializeAsync()
    {
        var appHost = await DistributedApplicationTestingBuilder.CreateAsync<Program>(Ct);
        // Fail now, rather than wait four minutes for a service nobody described.
        appHost.Resources.Select(r => r.Name).Intersect(Services).ShouldBe(Services, ignoreOrder: true);

        _app = await appHost.BuildAsync(Ct);
        await _app.StartAsync(Ct).WaitAsync(StartTimeout, Ct);
        foreach (var service in Services)
            await _app.ResourceNotifications.WaitForResourceHealthyAsync(service, Ct).WaitAsync(StartTimeout, Ct);
    }

    public ValueTask DisposeAsync() => _app?.DisposeAsync() ?? ValueTask.CompletedTask;

    [Fact]
    public async Task One_order_crosses_three_services_and_survives_the_death_of_a_neighbour()
    {
        using var ordering = _app.CreateHttpClient("ordering");
        using var inventory = _app.CreateHttpClient("inventory");

        // The order takes its price from Catalog and its stock from Inventory.
        var placed = await ordering.PostAsJsonAsync("/orders", new { sku = "CASE", quantity = 2 }, Ct);
        placed.StatusCode.ShouldBe(HttpStatusCode.Created, await placed.Content.ReadAsStringAsync(Ct));
        (await placed.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("total").GetDecimal().ShouldBe(500_000m);
        (await inventory.GetFromJsonAsync<JsonElement>("/stock/CASE", Ct)).GetProperty("available").GetInt32().ShouldBe(998);

        // Inventory dies.
        (await _app.ResourceCommands.ExecuteCommandAsync("inventory", KnownResourceCommands.StopCommand, Ct)).Success.ShouldBeTrue();

        // New orders fail cleanly; Ordering is neither dead nor "not ready", and still shows the orders it has.
        (await ordering.PostAsJsonAsync("/orders", new { sku = "CASE", quantity = 1 }, Ct)).StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        (await ordering.GetAsync("/health/live", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ordering.GetAsync("/health/ready", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ordering.GetAsync(placed.Headers.Location, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }
}
