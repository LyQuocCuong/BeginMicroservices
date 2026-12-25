using ShopFlow.Messaging;

namespace ShopFlow.Ordering;

public enum CheckoutResult { Placed, AlreadyPlaced, OutOfStock, UnknownProduct }

/// <summary>
/// After. Only one question needs an answer before we may say "thank you": is there stock?
/// Everything else is a consequence of the order, so it is told as an event.
/// </summary>
public sealed class Checkout(Prices prices, ServiceClients services, OrderStore orders, Outbox outbox, TimeProvider clock, IConfiguration configuration)
{
    private readonly bool _thin = configuration.GetValue<bool>("Lab:ThinEvents");

    public async Task<CheckoutResult> PlaceAsync(CheckoutRequest request, CancellationToken ct)
    {
        if (await prices.QuoteAsync(request.Lines, ct) is not { } quote) return CheckoutResult.UnknownProduct;
        if (!await services.ReserveAsync(request.OrderId, request.Lines, ct)) return CheckoutResult.OutOfStock;

        var order = new Order(request.OrderId, request.CustomerId, Order.Pending, quote.Total, quote.Lines, clock.GetUtcNow(), quote.AsOf);
        var inserted = false;
        try
        {
            await outbox.CommitAsync(async (tx, bus) =>
            {
                inserted = await OrderStore.InsertAsync(tx, order, ct);
                if (inserted) await bus.PublishAsync<object>(_thin ? new OrderPlacedThin(order.Id) : OrderPlaced.From(order));
            }, ct);
        }
        catch
        {
            // Give the stock back only when we are sure there is no order (a commit can succeed and still throw).
            if (await orders.FindAsync(order.Id) is null) await services.ReleaseAsync(order.Id);
            throw;
        }
        return inserted ? CheckoutResult.Placed : CheckoutResult.AlreadyPlaced;
    }
}
