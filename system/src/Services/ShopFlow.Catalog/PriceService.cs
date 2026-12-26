using Grpc.Core;
using ShopFlow.Contracts.Catalog.V1;

namespace ShopFlow.Catalog;

/// <summary>
/// For the other services. The whole order in one call and one query, never one per product (Lab 05). Straight from the database:
/// the cache may SHOW a price, only the database may CHARGE one (Lab 13).
/// </summary>
public sealed class PriceService(ProductStore products) : CatalogPrices.CatalogPricesBase
{
    public const int MaxBatch = 200;

    public override async Task<GetPricesResponse> GetPrices(GetPricesRequest request, ServerCallContext context)
    {
        if (request.Skus.Count > MaxBatch)
            throw new RpcException(new Status(StatusCode.InvalidArgument, $"at most {MaxBatch} SKUs per call, got {request.Skus.Count}"));

        // The token fires at the caller's deadline: no query for an answer nobody waits for.
        var found = await products.ListAsync([.. request.Skus], context.CancellationToken);
        return new GetPricesResponse
        {
            Prices = { found.Select(p => new Price { Sku = p.Sku, Currency = "VND", Amount = (long)p.Price }) },
            UnknownSkus = { request.Skus.Except(found.Select(p => p.Sku)) },
        };
    }
}
