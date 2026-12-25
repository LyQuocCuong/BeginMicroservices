using Grpc.Core;
using Grpc.Net.Client;
using ShopFlow.Contracts.Inventory.V1;

namespace ShopFlow.Bench;

/// <summary>A small client of the stock stream. Ctrl+C cancels the call; look at /stats of Inventory before and after.</summary>
public static class Watch
{
    public static async Task RunAsync(string inventoryUrl)
    {
        using var stop = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };

        using var channel = GrpcChannel.ForAddress(inventoryUrl);
        var request = new WatchStockRequest { Skus = { "SKU-000001", "SKU-000002", "SKU-000003" } };
        // No deadline: this call is meant to stay open. Cancellation ends it.
        using var call = new InventoryStock.InventoryStockClient(channel).WatchStock(request, cancellationToken: stop.Token);
        try
        {
            await foreach (var level in call.ResponseStream.ReadAllAsync())
                Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff}  {level.Sku}  {level.OnHand}");
        }
        catch (RpcException e) when (e.StatusCode == StatusCode.Cancelled) { Console.WriteLine("stopped watching"); }
    }
}
