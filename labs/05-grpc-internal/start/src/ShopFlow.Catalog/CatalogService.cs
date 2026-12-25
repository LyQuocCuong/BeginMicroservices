using Grpc.Core;
using ShopFlow.Contracts.Catalog.V1;
using ShopFlow.Contracts.Inventory.V1;

namespace ShopFlow.Catalog;

public sealed class CatalogService(PriceList prices, InventoryStock.InventoryStockClient inventory) : CatalogPrices.CatalogPricesBase
{
    public const int MaxBatch = 200;

    public override Task<Price> GetPrice(GetPriceRequest request, ServerCallContext context) =>
        Task.FromResult(prices.Find(request.Sku) is { } found
            ? ToMessage(found)
            : throw new RpcException(new Status(StatusCode.NotFound, $"unknown SKU '{request.Sku}'")));

    // TODO Lab 05 (1): the batch.
    //   - more than MaxBatch SKUs: refuse with a gRPC status that says "your request is wrong" (see GetPrice for how to fail)
    //   - ask PriceList ONCE for all SKUs; calling Find in a loop is the same N+1, hidden in the server
    //   - a SKU that Catalog does not know must not fail the call: report it in unknown_skus
    public override Task<GetPricesResponse> GetPrices(GetPricesRequest request, ServerCallContext context) =>
        throw new NotImplementedException("TODO Lab 05 (1)");

    public override async Task<GetOffersResponse> GetOffers(GetOffersRequest request, ServerCallContext context)
    {
        // The second hop. See TODO 4 in CatalogHost: nothing hands on the caller's deadline yet.
        var stock = await inventory.GetStockAsync(new GetStockRequest { Skus = { request.Skus } });
        var onHand = stock.Levels.ToDictionary(l => l.Sku, l => l.OnHand);
        return new GetOffersResponse
        {
            Offers = { prices.FindMany(request.Skus).Select(p => new Offer { Price = ToMessage(p), OnHand = onHand.GetValueOrDefault(p.Sku) }) },
        };
    }

    private static Price ToMessage(ProductPrice p) => new() { Sku = p.Sku, PriceCents = p.Cents, Currency = p.Currency };
}
