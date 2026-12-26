using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using ShopFlow.Messaging;
using ShopFlow.Testing;

[assembly: AssemblyFixture(typeof(ShopFlow.Ordering.Tests.SharedInfrastructure))]

namespace ShopFlow.Ordering.Tests;

/// <summary>Started once for all test classes of this project.</summary>
public sealed class SharedInfrastructure : IAsyncLifetime
{
    public Infrastructure Infrastructure { get; } = new();
    public async ValueTask InitializeAsync() => await Infrastructure.StartAsync();
    public ValueTask DisposeAsync() => Infrastructure.DisposeAsync();
}

/// <summary>The real Ordering with a real database and a real broker. Fake are only the neighbours and the clock.</summary>
public sealed class OrderingHost : WebApplicationFactory<OrderingApp>
{
    private readonly string database, broker, prefix;

    public HttpClient Http { get; }
    public FakeCatalog Catalog { get; }
    public FakeTimeProvider Clock { get; } = new(DateTimeOffset.UtcNow);
    /// <summary>The same queues as the service has: here the test plays the neighbours.</summary>
    public Bus Bus { get; }

    private OrderingHost(string database, string broker, FakeCatalog catalog)
    {
        (this.database, this.broker, prefix, Catalog) = (database, broker, Infrastructure.NewPrefix(), catalog);
        Bus = new Bus(broker, prefix);
        Http = CreateClient();   // starts the service
    }

    public static async Task<OrderingHost> StartAsync(SharedInfrastructure shared) =>
        new(await shared.Infrastructure.NewDatabaseAsync(), await shared.Infrastructure.BrokerAsync(), await FakeCatalog.StartAsync());

    protected override void ConfigureWebHost(IWebHostBuilder host) => host
        .UseSetting("ConnectionStrings:database", database)
        .UseSetting("ConnectionStrings:rabbitmq", broker)
        .UseSetting("Messaging:Prefix", prefix)
        .UseSetting("Catalog:Url", Catalog.Url)
        .ConfigureTestServices(services => services.AddSingleton<TimeProvider>(Clock));

    public Task<HttpResponseMessage> PlaceAsync(CancellationToken ct, string sku = "TEA-01", int quantity = 1, string customer = "C-1042") =>
        Http.PostAsJsonAsync("/orders", new PlaceOrder(customer, sku, quantity), ct);

    public async Task<Order> PlacedAsync(CancellationToken ct, string sku = "TEA-01", int quantity = 1, string customer = "C-1042")
    {
        using var response = await PlaceAsync(ct, sku, quantity, customer);
        response.StatusCode.ShouldBe(System.Net.HttpStatusCode.Created, await response.Content.ReadAsStringAsync(ct));
        return (await response.Content.ReadFromJsonAsync<Order>(ct))!;
    }

    public async Task<Order> OrderAsync(Guid id, CancellationToken ct) => (await Http.GetFromJsonAsync<Order>($"/orders/{id}", ct))!;

    public Task<Order> OrderBecomesAsync(Guid id, string status, CancellationToken ct) => Wait.UntilAsync(() => OrderAsync(id, ct), order => order.Status == status, ct);

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await Bus.DisposeAsync();
        await Catalog.DisposeAsync();
    }
}
