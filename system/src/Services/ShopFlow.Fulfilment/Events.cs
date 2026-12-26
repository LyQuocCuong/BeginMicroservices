using Wolverine.Attributes;

namespace ShopFlow.Fulfilment;

// Copied from contracts/shopflow.asyncapi.yaml: only the fields Fulfilment uses, the rest is ignored.

[MessageIdentity("com.shopflow.ordering.order-placed.v1")]
public sealed record OrderPlaced(Guid OrderId, decimal Total, int InstallmentMonths = 0);

/// <summary>Orders that are paid at once are none of our business: Payment charges them.</summary>
public sealed class OrderPlacedHandler(FulfilmentDesk desk, ApprovalPolicy policy)
{
    private const decimal DownPaymentShare = 0.3m;

    public async Task Handle(OrderPlaced order, CancellationToken ct)
    {
        if (order.InstallmentMonths == 0) return;
        try
        {
            await desk.StartAsync(new(order.OrderId, Math.Ceiling(order.Total * DownPaymentShare), policy), ct);
        }
        catch (TemporalAwayException)
        {
            // The message goes back to RabbitMQ (Program.cs). The pause is here because there is no database that could remember
            // "again in two seconds", and without a pause the message would run in circles.
            await Task.Delay(TimeSpan.FromSeconds(2), ct);
            throw;
        }
    }
}
