using Grpc.Net.Client;
using ShopFlow.Cart;
using ShopFlow.Catalog;
using ShopFlow.Contracts.Catalog.V1;
using ShopFlow.Contracts.Inventory.V1;
using ShopFlow.Hosting;
using ShopFlow.Inventory;

namespace ShopFlow.Lab05.Tests;

/// <summary>Real Kestrel hosts on free ports, new ones for every test: Cart → Catalog → Inventory.</summary>
public abstract class ShopTest : IAsyncLifetime
{
    private readonly List<IDisposable> _clients = [];

    protected static CancellationToken Ct => TestContext.Current.CancellationToken;
    protected static readonly string[] CartSkus = [.. Enumerable.Range(1, 40).Select(i => $"SKU-{i:D6}")];

    protected ServiceHost Inventory { get; private set; } = null!;
    protected ServiceHost Catalog { get; private set; } = null!;
    protected CatalogPrices.CatalogPricesClient CatalogClient { get; private set; } = null!;
    protected InventoryStock.InventoryStockClient InventoryClient { get; private set; } = null!;

    protected PriceList Prices => Catalog.Get<PriceList>();
    protected StockBook Stock => Inventory.Get<StockBook>();
    protected StockFault Fault => Inventory.Get<StockFault>();

    public async ValueTask InitializeAsync()
    {
        Inventory = await InventoryHost.StartAsync();
        Catalog = await CatalogHost.StartAsync(Inventory.GrpcUrl);
        CatalogClient = new(Channel(Catalog.GrpcUrl));
        InventoryClient = new(Channel(Inventory.GrpcUrl));
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var client in _clients) client.Dispose();
        await Catalog.DisposeAsync();
        await Inventory.DisposeAsync();
        GC.SuppressFinalize(this);
    }

    protected CartPrices Cart(TimeSpan? timeLimit = null) =>
        new(Track(new HttpClient { BaseAddress = Catalog.RestUrl }), CatalogClient, timeLimit ?? TimeSpan.FromSeconds(10));

    protected GrpcChannel Channel(Uri url) => Track(GrpcChannel.ForAddress(url));

    protected T Track<T>(T client) where T : IDisposable { _clients.Add(client); return client; }

    /// <summary>Waits for a state, not for a time. Fails after 10 seconds with the last value seen.</summary>
    protected static async Task EventuallyAsync(Func<int> value, int expected, string what)
    {
        var giveUp = Environment.TickCount64 + 10_000;
        while (value() != expected && Environment.TickCount64 < giveUp) await Task.Delay(10, Ct);
        value().ShouldBe(expected, what);
    }
}
