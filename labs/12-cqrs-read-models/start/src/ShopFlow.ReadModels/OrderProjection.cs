namespace ShopFlow.ReadModels;

/// <summary>Event in, new document out. Pure: no database, no clock. The same events give the same document in every generation.</summary>
public static class OrderProjection
{
    /// <summary>
    /// Applies an event in the order of <see cref="OrderEvent.Sequence"/>, whatever the order of arrival.
    /// Returns the SAME instance when there is nothing to change.
    /// </summary>
    public static OrderView Apply(OrderView? view, OrderEvent e, PersonalData person)
    {
        // TODO Lab 12 (1): events can come twice, too early or too late. Compare e.Sequence with view.Version:
        //   - seen before (applied, or already waiting): return the same instance, so that nothing is written;
        //   - the next one: apply it, then apply the waiting events that fit now;
        //   - further ahead: keep it in view.Pending (sorted, once) and leave the rest of the document alone.
        // ApplyAsItComes below does the work for ONE event. Right now it is called for everything, in the order of arrival.
        return ApplyAsItComes(view, e, person);
    }

    /// <summary>Overwrites with whatever arrives. On its own it is wrong (Break 1).</summary>
    public static OrderView ApplyAsItComes(OrderView? view, OrderEvent e, PersonalData person)
    {
        view = (view ?? new OrderView { OrderId = e.OrderId }) with { Version = e.Sequence };
        var at = e.OccurredAt.UtcDateTime;
        return e.Type switch
        {
            OrderEventType.OrderPlaced => view with
            {
                Status = OrderStatus.Placed, PlacedAt = at, CustomerId = e.CustomerId, Country = e.Country, Amount = e.Amount, Lines = e.Lines ?? [],
                CustomerName = person.Name, Phone = person.Phone, Address = person.Address,
            },
            OrderEventType.OrderPaid => view with { Status = OrderStatus.Paid, PaidAt = at, PaymentMethod = e.PaymentMethod },
            OrderEventType.OrderShipped => view with { Status = OrderStatus.Shipped, ShippedAt = at, Carrier = e.Carrier, TrackingCode = e.TrackingCode },
            _ => view,      // an event type of the future: nothing to show, but it does count for the version
        };
    }
}
