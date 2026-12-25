using ShopFlow.Messaging;

namespace ShopFlow.Ordering;

/// <summary>
/// Before. Five calls, one after another; each new team adds a line HERE. Kept next to the new one only to compare them.
/// </summary>
public sealed class CheckoutChain(ServiceClients services, Outbox outbox, TimeProvider clock)
{
    public async Task<CheckoutResult> PlaceAsync(CheckoutRequest request, CancellationToken ct)
    {
        var lines = new List<OrderLine>();
        foreach (var line in request.Lines)
        {
            if (await services.PriceAsync(line.Sku, ct) is not { } price) return CheckoutResult.UnknownProduct;
            lines.Add(new OrderLine(line.Sku, line.Quantity, price.Amount));
        }
        if (!await services.ReserveAsync(request.OrderId, request.Lines, ct)) return CheckoutResult.OutOfStock;

        var now = clock.GetUtcNow();
        var order = new Order(request.OrderId, request.CustomerId, Order.Paid, lines.Sum(l => l.Quantity * l.UnitPrice), lines, now, now);
        try
        {
            await services.WorkAsync("payment", OrderPlaced.From(order), ct);
            await services.WorkAsync("notification", OrderPlaced.From(order), ct);
            await services.WorkAsync("loyalty", OrderPlaced.From(order), ct);
        }
        catch
        {
            // The stock goes back. The money and the e-mail do not: whoever wrote this forgot the refund.
            await services.ReleaseAsync(order.Id);
            throw;
        }
        await outbox.CommitAsync((tx, _) => OrderStore.InsertAsync(tx, order, ct), ct);
        return CheckoutResult.Placed;
    }
}
