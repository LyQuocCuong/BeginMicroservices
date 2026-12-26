namespace ShopFlow.Catalog;

public sealed class Checkout(CatalogDatabase database, Storefront store)
{
    public async Task<CheckoutResult> PlaceAsync(CheckoutRequest order, CancellationToken ct)
    {
        // TODO Lab 13 (4b): the price below comes from the cache, so it can be old, and it ignores negotiated prices.
        //   Which source may decide what a customer pays? And when that price differs from order.PriceShown, do not charge anything:
        //   answer PriceChanged with the current price.
        if (await store.GetProductAsync(order.ProductId, ct) is not { Price: var price })
            return new(CheckoutOutcome.UnknownProduct, 0);

        await database.InsertOrderAsync(order, price, ct);
        return new(CheckoutOutcome.Placed, price);
    }
}
