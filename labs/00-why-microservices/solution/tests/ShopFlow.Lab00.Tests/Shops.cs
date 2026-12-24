extern alias host;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using ShopFlow.Shop;
using HostProgram = host::Program;

namespace ShopFlow.Lab00.Tests;

/// <summary>One host in one role, in memory.</summary>
public sealed class ShopHost(string role, int stock, Action<IServiceCollection>? services = null)
    : WebApplicationFactory<HostProgram>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("Role", role);
        builder.UseSetting("Stock", stock.ToString());
        if (services is not null) builder.ConfigureTestServices(services);
    }
}

/// <summary>The same shop, built both ways. Tests talk to <see cref="Checkout"/> and read the stock.</summary>
public sealed class Shop : IDisposable
{
    private readonly List<IDisposable> _hosts = [];

    public required HttpClient Checkout { get; init; }
    public required HttpClient Inventory { get; init; }

    public static Shop Create(string architecture, int stock = 10) =>
        architecture == "monolith" ? Monolith(stock) : Services(stock);

    public static Shop Monolith(int stock = 10)
    {
        var host = new ShopHost("Monolith", stock);
        var shop = new Shop { Checkout = host.CreateClient(), Inventory = host.CreateClient() };
        shop._hosts.Add(host);
        return shop;
    }

    public static Shop Services(int stock = 10, HttpMessageHandler? payment = null, Func<HttpMessageHandler, HttpMessageHandler>? inventory = null)
    {
        var catalogHost = new ShopHost("Catalog", stock);
        var inventoryHost = new ShopHost("Inventory", stock);
        var paymentHost = new ShopHost("Payment", stock);
        var inventoryHandler = inventoryHost.Server.CreateHandler();
        var checkoutHost = new ShopHost("Checkout", stock, services =>
        {
            Route<ICatalog>(services, catalogHost.Server.CreateHandler());
            Route<IInventory>(services, inventory?.Invoke(inventoryHandler) ?? inventoryHandler);
            Route<IPayments>(services, payment ?? paymentHost.Server.CreateHandler());
        });
        var shop = new Shop { Checkout = checkoutHost.CreateClient(), Inventory = inventoryHost.CreateClient() };
        shop._hosts.AddRange([catalogHost, inventoryHost, paymentHost, checkoutHost]);
        return shop;
    }

    // A typed client registered as AddHttpClient<ICatalog, HttpCatalog> is named after the interface.
    private static void Route<TClient>(IServiceCollection services, HttpMessageHandler handler) =>
        services.AddHttpClient(typeof(TClient).Name).ConfigurePrimaryHttpMessageHandler(() => handler);

    public void Dispose()
    {
        foreach (var host in _hosts) host.Dispose();
    }
}

/// <summary>A service that is down: the connection is refused.</summary>
public sealed class DownHandler : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
        throw new HttpRequestException("Connection refused");
}

/// <summary>A service that dies after answering <paramref name="survive"/> requests.</summary>
public sealed class DiesAfter(int survive, HttpMessageHandler inner) : DelegatingHandler(inner)
{
    private int _calls;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
        Interlocked.Increment(ref _calls) > survive
            ? throw new HttpRequestException("Connection refused")
            : base.SendAsync(request, ct);
}
