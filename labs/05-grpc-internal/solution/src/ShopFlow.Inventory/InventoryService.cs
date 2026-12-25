using Grpc.Core;
using ShopFlow.Contracts.Inventory.V1;

namespace ShopFlow.Inventory;

public sealed class InventoryService(StockBook stock, StockFault fault) : InventoryStock.InventoryStockBase
{
    public override async Task<GetStockResponse> GetStock(GetStockRequest request, ServerCallContext context)
    {
        // The token fires when the caller cancels, disconnects, or its deadline passes. Everything that waits must get it:
        // the runtime aborts the HTTP request, but it cannot stop a method that does not listen.
        await fault.WaitAsync(context.CancellationToken);

        return new GetStockResponse { Levels = { request.Skus.Select(Level) } };
    }

    public override async Task WatchStock(WatchStockRequest request, IServerStreamWriter<StockLevel> responses, ServerCallContext context)
    {
        using var watch = stock.Watch(request.Skus);
        try
        {
            while (true)
            {
                var sku = await watch.NextAsync(context.CancellationToken);
                await responses.WriteAsync(Level(sku), context.CancellationToken);
            }
        }
        catch (OperationCanceledException) when (context.CancellationToken.IsCancellationRequested)
        {
            // The normal end of a stream without an end: the client left. `using` removes the watcher.
        }
    }

    private StockLevel Level(string sku) => new() { Sku = sku, OnHand = stock.OnHand(sku) };
}
