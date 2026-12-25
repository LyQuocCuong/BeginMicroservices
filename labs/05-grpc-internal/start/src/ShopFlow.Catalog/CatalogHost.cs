using ShopFlow.Contracts.Inventory.V1;
using ShopFlow.Hosting;

namespace ShopFlow.Catalog;

// The REST contract, kept next to gRPC so that both can be measured against the same data.
public sealed record PriceDto(string Sku, decimal Price, string Currency);
public sealed record PriceBatchRequest(string[] Skus);
public sealed record PriceBatchResponse(PriceDto[] Prices, string[] UnknownSkus);

public static class CatalogHost
{
    /// <param name="inventory">gRPC address of Inventory (the second hop).</param>
    /// <param name="propagateDeadlines">False only for Break 1: the caller's deadline then stops at this service.</param>
    public static Task<ServiceHost> StartAsync(Uri inventory, bool propagateDeadlines = true, int restPort = 0, int grpcPort = 0) =>
        ServiceHost.StartAsync(
            services =>
            {
                services.AddSingleton<PriceList>();
                var client = services.AddGrpcClient<InventoryStock.InventoryStockClient>(o => o.Address = inventory);
                // TODO Lab 05 (4a): when propagateDeadlines is true, every call made with this client while serving a gRPC call must
                //   inherit the deadline and the cancellation token of that call. The client factory has one method for it.
                _ = (client, propagateDeadlines);
            },
            app =>
            {
                app.MapGrpcService<CatalogService>();
                app.MapGet("/stats", (PriceList prices, CallTracker calls) => new { calls.Total, calls.Active, prices.Queries });
                app.MapGet("/prices/{sku}", (string sku, PriceList prices) =>
                    prices.Find(sku) is { } found ? Results.Ok(ToDto(found)) : Results.NotFound());
                app.MapPost("/prices/batch", (PriceBatchRequest request, PriceList prices) =>
                {
                    if (request.Skus.Length > CatalogService.MaxBatch) return Results.BadRequest();
                    var found = prices.FindMany(request.Skus);
                    return Results.Ok(new PriceBatchResponse([.. found.Select(ToDto)], [.. request.Skus.Except(found.Select(p => p.Sku))]));
                });
            },
            restPort, grpcPort);

    private static PriceDto ToDto(ProductPrice p) => new(p.Sku, p.Cents / 100m, p.Currency);
}
