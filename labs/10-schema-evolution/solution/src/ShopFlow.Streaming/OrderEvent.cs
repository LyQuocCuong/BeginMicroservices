namespace ShopFlow.Streaming;

public enum OrderEventType { OrderPlaced = 1, OrderPaid = 2, OrderShipped = 3 }

/// <param name="Value">In the smallest unit of the currency: dong, cent.</param>
public sealed record Money(long Value, string Currency);

/// <summary>
/// The event as the code of TODAY wants it. No version anywhere: <see cref="OrderReader"/> turns every old shape into this one.
/// </summary>
/// <param name="Sequence">Counts per order: 1, 2, 3...</param>
public sealed record OrderEvent(
    Guid EventId, string OrderId, int Sequence, OrderEventType Type, string Country, Money Amount, DateTimeOffset OccurredAt);

/// <summary>Made-up orders. Once the shop sells abroad, some of them are paid in SGD.</summary>
public static class SampleOrders
{
    /// <summary>The life of <paramref name="orders"/> orders: all placed, then all paid, then all shipped.</summary>
    /// <param name="abroad">Every n-th order comes from Singapore and is paid in SGD; 0 = all in Vietnam.</param>
    public static IEnumerable<OrderEvent> Create(int orders, int abroad = 0, string prefix = "SO")
    {
        var random = new Random(10);
        var people = Enumerable.Range(1, orders).Select(n => (Id: $"{prefix}-{n:D7}", Steps: random.Next(1, 400), Abroad: abroad > 0 && n % abroad == 0)).ToArray();
        foreach (var type in Enum.GetValues<OrderEventType>())
            foreach (var (id, steps, isAbroad) in people)
                yield return new OrderEvent(Guid.CreateVersion7(), id, (int)type, type, isAbroad ? "SG" : "VN",
                    isAbroad ? new Money(500 + steps * 25, "SGD") : new Money(50_000 + steps * 5_000, "VND"), DateTimeOffset.UtcNow);
    }
}
