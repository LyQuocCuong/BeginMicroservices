using Grpc.Core;
using Grpc.Net.Client;
using ShopFlow.Catalog;
using ShopFlow.Contracts.Catalog.V1;
using ShopFlow.Inventory;

namespace ShopFlow.Bench;

/// <summary>Break 1: Inventory stops answering. Who is still waiting two seconds later?</summary>
public static class Hang
{
    private const int Carts = 300;

    public static async Task RunAsync()
    {
        Console.WriteLine($"{Carts} carts ask Catalog for offers; Catalog asks Inventory; Inventory hangs. State after 2 seconds:");
        Console.WriteLine($"{"",-34}{"carts waiting",15}{"Catalog busy",15}{"Inventory busy",16}{"connections",13}");
        await RunAsync("no deadline", deadline: null, propagate: false);
        await RunAsync("500 ms deadline, first hop only", TimeSpan.FromMilliseconds(500), propagate: false);
        await RunAsync("500 ms deadline, propagated", TimeSpan.FromMilliseconds(500), propagate: true);
    }

    private static async Task RunAsync(string name, TimeSpan? deadline, bool propagate)
    {
        await using var inventory = await InventoryHost.StartAsync();
        using var proxy = new L4Proxy([inventory.Grpc]);   // only to count the connections Catalog opens
        await using var catalog = await CatalogHost.StartAsync(proxy.Url, propagate);
        using var channel = GrpcChannel.ForAddress(catalog.GrpcUrl);
        var client = new CatalogPrices.CatalogPricesClient(channel);
        var request = new GetOffersRequest { Skus = { "SKU-000001", "SKU-000002" } };
        await client.GetOffersAsync(request);

        inventory.Get<StockFault>().Hang();
        var carts = Enumerable.Range(0, Carts)
            .Select(_ => client.GetOffersAsync(request, deadline: DateTime.UtcNow + deadline).ResponseAsync).ToArray();
        await Task.Delay(TimeSpan.FromSeconds(2));

        Console.WriteLine($"{name,-34}{carts.Count(c => !c.IsCompleted),15}{catalog.Calls.Active,15}{inventory.Calls.Active,16}{proxy.Connections[0],13}");
        inventory.Get<StockFault>().Recover();
        await Task.WhenAll(carts.Select(async c => { try { await c; } catch (RpcException) { } }));
    }
}
