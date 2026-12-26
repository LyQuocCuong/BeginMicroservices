using System.Net.Http.Json;
using System.Text.Json;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ShopFlow.AppHost.Tests;

/// <summary>The real AppHost, started once for all tests: three containers and seven processes on random ports.</summary>
public sealed class RunningSystem : IAsyncLifetime
{
    private static readonly TimeSpan StartTimeout = TimeSpan.FromMinutes(4);
    private static readonly string[] Services = ["catalog", "inventory", "ordering", "payment", "notification", "web-bff", "gateway"];
    private DistributedApplication _app = null!;

    /// <summary>The way in for everybody outside. The key has a high rate limit, so tests do not disturb each other.</summary>
    public HttpClient Shop { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        using var timeout = new CancellationTokenSource(StartTimeout);
        var appHost = await DistributedApplicationTestingBuilder.CreateAsync<Program>(timeout.Token);
        // Fail now, rather than wait four minutes for a service nobody described.
        appHost.Resources.Select(r => r.Name).Intersect(Services).ShouldBe(Services, ignoreOrder: true);

        // Every service logs into the test output, and a stopped service makes its health check complain every few seconds.
        appHost.Services.AddLogging(logging => logging
            .AddFilter("ShopFlow.AppHost.Resources", LogLevel.Warning)
            .AddFilter("Microsoft.Extensions.Diagnostics.HealthChecks", LogLevel.None));

        _app = await appHost.BuildAsync(timeout.Token);
        await _app.StartAsync(timeout.Token);
        await Task.WhenAll(Services.Select(service => _app.ResourceNotifications.WaitForResourceHealthyAsync(service, timeout.Token)));

        Shop = Client("gateway");
        Shop.DefaultRequestHeaders.Add("X-Api-Key", "demo-key-storefront");

        // The first order meets processes that have never run this code; a time limit may expire. Do what a customer does:
        // repeat it with the same key.
        var key = Guid.NewGuid().ToString();
        await Eventually.HoldsAsync(async () => (await PlaceAsync(timeout.Token, "CASE", 1, key)).IsSuccessStatusCode.ShouldBeTrue(), timeout.Token);
    }

    /// <summary>Straight to one service, past the gateway: for looking inside, not for what a customer does.</summary>
    public HttpClient Client(string service) => _app.CreateHttpClient(service, "http");

    public async Task<Uri> BrokerAsync(CancellationToken ct) => new((await _app.GetConnectionStringAsync("rabbitmq", ct))!);

    public async Task StopAsync(string service, CancellationToken ct) =>
        (await _app.ResourceCommands.ExecuteCommandAsync(service, KnownResourceCommands.StopCommand, ct)).Success.ShouldBeTrue();

    public async Task StartAsync(string service, CancellationToken ct)
    {
        (await _app.ResourceCommands.ExecuteCommandAsync(service, KnownResourceCommands.StartCommand, ct)).Success.ShouldBeTrue();
        await _app.ResourceNotifications.WaitForResourceHealthyAsync(service, ct).WaitAsync(StartTimeout, ct);
    }

    public async Task<HttpResponseMessage> PlaceAsync(CancellationToken ct, string sku, int quantity, string? key = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/orders");
        request.Headers.Add("Idempotency-Key", key ?? Guid.NewGuid().ToString());
        request.Content = JsonContent.Create(new { customerId = "C-1042", lines = new[] { new { sku, quantity } } });
        return await Shop.SendAsync(request, ct);
    }

    public async Task<JsonElement> OrderPageAsync(Guid order, CancellationToken ct) =>
        await Shop.GetFromJsonAsync<JsonElement>($"/web/orders/{order}", ct);

    public async Task<int> StockAsync(string sku, CancellationToken ct)
    {
        using var inventory = Client("inventory");
        return (await inventory.GetFromJsonAsync<JsonElement>($"/stock?skus={sku}", ct))[0].GetProperty("available").GetInt32();
    }

    public async ValueTask DisposeAsync()
    {
        Shop?.Dispose();
        if (_app is not null) await _app.DisposeAsync();
    }
}

public static class Eventually
{
    /// <summary>Waits for a condition, not for a time: returns as soon as the assertion holds.</summary>
    public static async Task HoldsAsync(Func<Task> assertion, CancellationToken ct, int seconds = 60)
    {
        var giveUp = DateTime.UtcNow.AddSeconds(seconds);
        while (true)
        {
            try { await assertion(); return; }
            catch (Exception ex) when (ex is ShouldAssertException or HttpRequestException && DateTime.UtcNow < giveUp) { await Task.Delay(100, ct); }
        }
    }
}
