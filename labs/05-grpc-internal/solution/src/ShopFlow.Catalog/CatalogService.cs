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

    public override Task<GetPricesResponse> GetPrices(GetPricesRequest request, ServerCallContext context)
    {
        if (request.Skus.Count > MaxBatch)
            throw new RpcException(new Status(StatusCode.InvalidArgument, $"at most {MaxBatch} SKUs per call, got {request.Skus.Count}"));

        var found = prices.FindMany(request.Skus);   // one query, not one per SKU
        return Task.FromResult(new GetPricesResponse
        {
            Prices = { found.Select(ToMessage) },
            UnknownSkus = { request.Skus.Except(found.Select(p => p.Sku)) },
        });
    }

    public override async Task<GetOffersResponse> GetOffers(GetOffersRequest request, ServerCallContext context)
    {
        // No deadline and no token here: EnableCallContextPropagation (CatalogHost) hands on the caller's.
        var stock = await inventory.GetStockAsync(new GetStockRequest { Skus = { request.Skus } });
        var onHand = stock.Levels.ToDictionary(l => l.Sku, l => l.OnHand);
        return new GetOffersResponse
        {
            Offers = { prices.FindMany(request.Skus).Select(p => new Offer { Price = ToMessage(p), OnHand = onHand.GetValueOrDefault(p.Sku) }) },
        };
    }

    private static Price ToMessage(ProductPrice p) => new() { Sku = p.Sku, PriceCents = p.Cents, Currency = p.Currency };
}
