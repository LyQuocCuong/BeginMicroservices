using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ShopFlow.Tests;

namespace ShopFlow.AppHost.Tests;

/// <summary>The real AppHost, started once for all tests: 13 containers and nine processes on random ports.</summary>
public sealed class RunningSystem : IAsyncLifetime
{
    private static readonly TimeSpan StartTimeout = TimeSpan.FromMinutes(4);
    private static readonly string[] Services = ["catalog", "inventory", "ordering", "payment", "notification", "fulfilment", "order-history", "web-bff", "gateway"];
    private DistributedApplication _app = null!;

    /// <summary>The way in for everybody outside: the customer Lan. The key has a high rate limit, so tests do not disturb each other.</summary>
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
        await Task.WhenAll(Services.Append("keycloak").Select(service => _app.ResourceNotifications.WaitForResourceHealthyAsync(service, timeout.Token)));

        Shop = Outside(Caller.Customer("lan"));

        // The first order meets processes that have never run this code; a time limit may expire. Do what a customer does:
        // repeat it with the same key.
        var key = Guid.NewGuid().ToString();
        await Eventually.HoldsAsync(async () => (await PlaceAsync(timeout.Token, "CASE", 1, key)).IsSuccessStatusCode.ShouldBeTrue(), timeout.Token);
    }

    /// <summary>Through the gateway, like everybody outside. Null: not signed in.</summary>
    public HttpClient Outside(Caller? caller)
    {
        var client = Client("gateway", caller);
        client.DefaultRequestHeaders.Add("X-Api-Key", "demo-key-storefront");
        return client;
    }

    /// <summary>Straight to one service, past the gateway: for looking inside, not for what a customer does.</summary>
    public HttpClient Client(string service, Caller? caller = null) => caller is null
        ? _app.CreateHttpClient(service, "http")
        : new(new SignedIn(_app.GetEndpoint("keycloak", "http"), caller)) { BaseAddress = _app.GetEndpoint(service, "http") };

    public async Task<Uri> BrokerAsync(CancellationToken ct) => new((await _app.GetConnectionStringAsync("rabbitmq", ct))!);

    public string KafkaAddress => $"127.0.0.1:{_app.GetEndpoint("kafka", "client").Port}";

    /// <summary>One of the containers that watch: tempo, prometheus, alertmanager.</summary>
    public HttpClient Watcher(string name) => _app.CreateHttpClient(name, "http");

    /// <summary>Freezes a container: it accepts connections and never answers, like a server behind a broken network. Dispose = it goes on.</summary>
    public async Task<IAsyncDisposable> FreezeAsync(string container, CancellationToken ct)
    {
        var found = await _app.ResourceNotifications.WaitForResourceAsync(container, e => e.Snapshot.State == KnownResourceStates.Running, ct);
        var id = (string)found.Snapshot.Properties.Single(p => p.Name == "container.id").Value!;
        await DockerAsync("pause", id);
        return new Frozen(id);
    }

    private sealed class Frozen(string id) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync() => await DockerAsync("unpause", id);
    }

    private static async Task DockerAsync(string command, string container)
    {
        using var docker = Process.Start(new ProcessStartInfo("docker", [command, container]) { RedirectStandardOutput = true })!;
        await docker.WaitForExitAsync();
        docker.ExitCode.ShouldBe(0);
    }

    /// <summary>
    /// The answer of the command is not used: Aspire asks for about 15 seconds and then says "failed", while a process on Windows
    /// needs 11 to 18 seconds to end. The state tells the truth.
    /// </summary>
    public async Task StopAsync(string service, CancellationToken ct)
    {
        await _app.ResourceCommands.ExecuteCommandAsync(service, KnownResourceCommands.StopCommand, ct);
        await _app.ResourceNotifications.WaitForResourceAsync(service, KnownResourceStates.TerminalStates, ct).WaitAsync(TimeSpan.FromMinutes(1), ct);
    }

    public async Task StartAsync(string service, CancellationToken ct)
    {
        (await _app.ResourceCommands.ExecuteCommandAsync(service, KnownResourceCommands.StartCommand, ct)).Success.ShouldBeTrue();
        await _app.ResourceNotifications.WaitForResourceHealthyAsync(service, ct).WaitAsync(StartTimeout, ct);
    }

    public async Task<HttpResponseMessage> PlaceAsync(CancellationToken ct, string sku, int quantity, string? key = null, decimal? expectedTotal = null,
        int? installmentMonths = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/orders");
        request.Headers.Add("Idempotency-Key", key ?? Guid.NewGuid().ToString());
        request.Content = JsonContent.Create(new { lines = new[] { new { sku, quantity } }, expectedTotal, installmentMonths });
        return await Shop.SendAsync(request, ct);
    }

    public async Task<JsonElement> OrderPageAsync(Guid order, CancellationToken ct) =>
        await Shop.GetFromJsonAsync<JsonElement>($"/web/orders/{order}", ct);

    /// <param name="placed">The order that was just placed: the page should wait a moment for it.</param>
    public async Task<JsonElement> HistoryPageAsync(CancellationToken ct, Guid? placed = null) =>
        await Shop.GetFromJsonAsync<JsonElement>("/web/my/orders" + (placed is { } id ? $"?orderId={id}&version=1" : ""), ct);

    public async Task<int> StockAsync(string sku, CancellationToken ct)
    {
        using var inventory = Client("inventory", Caller.Service("web-bff", "stock.read"));
        return (await inventory.GetFromJsonAsync<JsonElement>($"/stock?skus={sku}", ct))[0].GetProperty("available").GetInt32();
    }

    public async ValueTask DisposeAsync()
    {
        Shop?.Dispose();
        if (_app is not null) await _app.DisposeAsync();
    }
}
