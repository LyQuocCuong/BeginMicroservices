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
        view ??= new OrderView { OrderId = e.OrderId };

        // Seen before: at-least-once delivery, or a replay.
        if (e.Sequence <= view.Version || view.Pending.Any(p => p.Sequence == e.Sequence)) return view;

        // A gap: something in front of this event is missing. Keep the event, but do not show it yet.
        if (e.Sequence > view.Version + 1)
            return view with { Pending = [.. view.Pending.Append(new PendingEvent(e.Sequence, e.ToBytes())).OrderBy(p => p.Sequence)] };

        view = ApplyAsItComes(view, e, person);
        while (view.Pending is [var next, ..] && next.Sequence == view.Version + 1)        // the gap is closed: catch up
            view = ApplyAsItComes(view, OrderEvent.FromBytes(next.Event), person) with { Pending = [.. view.Pending.Skip(1)] };
        return view;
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
