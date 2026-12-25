using ShopFlow.Messaging;

namespace ShopFlow.Ordering;

public enum CheckoutResult { Placed, AlreadyPlaced, OutOfStock, UnknownProduct }

/// <summary>
/// After. Which question needs an answer before we may say "thank you", and which work is only a consequence of the order?
/// </summary>
public sealed class Checkout(Prices prices, ServiceClients services, OrderStore orders, Outbox outbox, TimeProvider clock, IConfiguration configuration)
{
    private readonly bool _thin = configuration.GetValue<bool>("Lab:ThinEvents");

    public async Task<CheckoutResult> PlaceAsync(CheckoutRequest request, CancellationToken ct)
    {
        // TODO Lab 08 (1): decide what the customer has to wait for, and only wait for that.
        //   - Price: ask `prices` (our own copy). Null means that a product does not exist.
        //   - Stock: the ONE question that needs an answer now. False means out of stock.
        //   - Order (status Pending) and its event: through `outbox`, in one commit. Publish only when InsertAsync really
        //     inserted; a repeated request is AlreadyPlaced. Publish OrderPlacedThin when _thin is set, else the fat event.
        //   - If the commit throws: give the stock back, but only when you are sure that the order is not in the database.
        //   Payment, Notification and Loyalty do not appear here at all.
        _ = (prices, services, orders, outbox, clock, _thin);
        await Task.CompletedTask;
        throw new NotImplementedException("TODO Lab 08 (1)");
    }
}
