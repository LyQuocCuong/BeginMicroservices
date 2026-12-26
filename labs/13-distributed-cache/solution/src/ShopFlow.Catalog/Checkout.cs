namespace ShopFlow.Catalog;

/// <summary>Money rule: the cache may SHOW a price, only the database may CHARGE one.</summary>
public sealed class Checkout(CatalogDatabase database)
{
    public async Task<CheckoutResult> PlaceAsync(CheckoutRequest order, CancellationToken ct)
    {
        if (await database.PriceForAsync(order.ProductId, order.CustomerId, ct) is not { } price)
            return new(CheckoutOutcome.UnknownProduct, 0);

        // The customer saw an older price. Do not charge the new one silently: ask.
        if (price != order.PriceShown) return new(CheckoutOutcome.PriceChanged, price);

        await database.InsertOrderAsync(order, price, ct);
        return new(CheckoutOutcome.Placed, price);
    }
}
