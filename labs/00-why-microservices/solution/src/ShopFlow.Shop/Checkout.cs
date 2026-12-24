namespace ShopFlow.Shop;

/// <summary>Price → reserve → charge. The same code runs in the monolith and in the Checkout service.</summary>
public sealed class Checkout(ICatalog catalog, IInventory inventory, IPayments payments)
{
    public async Task<CheckoutResult> PlaceAsync(CheckoutRequest request, CancellationToken ct = default)
    {
        var price = await catalog.GetPriceAsync(request.Sku, ct);
        if (price is null) return new CheckoutResult(CheckoutStatus.UnknownProduct);

        if (!await inventory.ReserveAsync(request.Sku, request.Quantity, ct))
            return new CheckoutResult(CheckoutStatus.OutOfStock);

        // From here on the stock is taken. In a monolith one database transaction would undo it for us. Across
        // services nobody does: every exit that is not "placed" has to give the stock back itself.
        var orderId = Guid.CreateVersion7();
        var total = price.Value * request.Quantity;
        bool charged;
        try
        {
            charged = await payments.ChargeAsync(orderId, total, ct);
        }
        catch
        {
            // Not the caller's token: a customer who closes the browser must not leave the stock locked.
            await inventory.ReleaseAsync(request.Sku, request.Quantity, CancellationToken.None);
            throw;
        }

        if (charged) return new CheckoutResult(CheckoutStatus.Placed, orderId, total);

        await inventory.ReleaseAsync(request.Sku, request.Quantity, CancellationToken.None);
        return new CheckoutResult(CheckoutStatus.PaymentDeclined);
    }
}
