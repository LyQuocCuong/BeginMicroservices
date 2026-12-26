using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ShopFlow.Testing;

namespace ShopFlow.System.Tests;

/// <summary>
/// The few flows that bring in the money, through the real AppHost: three processes and two containers. They only prove what no
/// other test can see: that the services find each other and understand each other. All variants are in the component tests.
/// </summary>
public sealed class PaidOrderTests : IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private DistributedApplication app = null!;

    public async ValueTask InitializeAsync()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var host = await DistributedApplicationTestingBuilder.CreateAsync<Program>(limit.Token);
        // While things start, every health check fails a few times and says so at length.
        host.Services.AddLogging(logging => logging.AddFilter("ShopFlow.AppHost.Resources", LogLevel.Warning).AddFilter("Microsoft.Extensions.Diagnostics.HealthChecks", LogLevel.None));
        app = await host.BuildAsync(limit.Token);
        await app.StartAsync(limit.Token);
        await Task.WhenAll(new[] { "catalog", "ordering", "payment" }.Select(s => app.ResourceNotifications.WaitForResourceHealthyAsync(s, limit.Token)));
    }

    public ValueTask DisposeAsync() => app?.DisposeAsync() ?? ValueTask.CompletedTask;

    [Fact]
    public async Task An_order_is_priced_by_Catalog_and_paid_through_Payment()
    {
        using var ordering = app.CreateHttpClient("ordering", "http");
        using var placed = await ordering.PostAsJsonAsync("/orders", new { customerId = "C-1042", sku = "TEA-01", quantity = 2 }, Ct);
        placed.StatusCode.ShouldBe(HttpStatusCode.Created, await placed.Content.ReadAsStringAsync(Ct));
        var order = await Wait.UntilAsync(() => ordering.GetFromJsonAsync<JsonElement>(placed.Headers.Location, Ct),
            o => o.GetProperty("status").GetString() == "Paid", Ct);
        order.GetProperty("total").GetDecimal().ShouldBe(370_000);
    }
}
