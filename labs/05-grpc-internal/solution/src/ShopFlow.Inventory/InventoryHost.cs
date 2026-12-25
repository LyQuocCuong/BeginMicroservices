using ShopFlow.Hosting;

namespace ShopFlow.Inventory;

public static class InventoryHost
{
    public static Task<ServiceHost> StartAsync(int restPort = 0, int grpcPort = 0) => ServiceHost.StartAsync(
        services => services.AddSingleton<StockBook>().AddSingleton<StockFault>(),
        app =>
        {
            app.MapGrpcService<InventoryService>();
            app.MapGet("/stats", (StockBook stock, CallTracker calls) => new { calls.Total, calls.Active, stock.Watchers });
            app.MapPut("/stock/{sku}", (string sku, int onHand, StockBook stock) => { stock.Set(sku, onHand); return Results.NoContent(); });
        },
        restPort, grpcPort);
}
