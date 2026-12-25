using Grpc.Core;
using ShopFlow.Contracts.Inventory.V1;

namespace ShopFlow.Inventory;

public sealed class InventoryService(StockBook stock, StockFault fault) : InventoryStock.InventoryStockBase
{
    public override async Task<GetStockResponse> GetStock(GetStockRequest request, ServerCallContext context)
    {
        // TODO Lab 05 (4b): when the caller gives up, this wait must end too. ServerCallContext knows when that happens.
        await fault.WaitAsync(CancellationToken.None);

        return new GetStockResponse { Levels = { request.Skus.Select(Level) } };
    }

    // TODO Lab 05 (3): server streaming.
    //   - stock.Watch(...) gives a watch; dispose it on EVERY way out, otherwise the server keeps watchers whose client is gone
    //   - repeat: wait for the next SKU, then send its CURRENT level (Level(sku)) with responses.WriteAsync
    //   - the stream has no end of its own: it ends when the client cancels, and that is not an error
    public override Task WatchStock(WatchStockRequest request, IServerStreamWriter<StockLevel> responses, ServerCallContext context) =>
        throw new NotImplementedException("TODO Lab 05 (3)");

    private StockLevel Level(string sku) => new() { Sku = sku, OnHand = stock.OnHand(sku) };
}
