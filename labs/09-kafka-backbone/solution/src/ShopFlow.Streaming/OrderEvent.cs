using System.Text.Json;
using System.Text.Json.Serialization;

namespace ShopFlow.Streaming;

[JsonConverter(typeof(JsonStringEnumConverter<OrderEventType>))]
public enum OrderEventType { OrderPlaced = 1, OrderPaid = 2, OrderShipped = 3 }

/// <summary>One thing that happened to one order. <paramref name="Sequence"/> counts per order: 1, 2, 3...</summary>
public sealed record OrderEvent(
    Guid EventId, string OrderId, int Sequence, OrderEventType Type, string Country, decimal Amount, DateTimeOffset OccurredAt)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public byte[] ToBytes() => JsonSerializer.SerializeToUtf8Bytes(this, Json);
    public static OrderEvent FromBytes(byte[] value) => JsonSerializer.Deserialize<OrderEvent>(value, Json)!;
}

/// <summary>Made-up orders with the country mix of ShopFlow: most customers are in Vietnam.</summary>
public static class SampleOrders
{
    private static readonly (string Country, int Percent)[] Mix = [("VN", 70), ("SG", 10), ("TH", 8), ("MY", 6), ("ID", 4), ("PH", 2)];

    /// <summary>The life of <paramref name="orders"/> orders, spread evenly between two moments and sorted by time.</summary>
    public static IEnumerable<OrderEvent> Create(int orders, DateTimeOffset from, DateTimeOffset to, string prefix = "SO")
    {
        var random = new Random(9);
        var step = (to - from) / (orders * 3);
        var people = Enumerable.Range(1, orders)
            .Select(n => (Id: $"{prefix}-{n:D7}", Country: Pick(random.Next(100)), Amount: 50_000m + random.Next(1, 400) * 5_000m)).ToArray();
        var at = from;
        foreach (var type in Enum.GetValues<OrderEventType>())
            foreach (var (id, country, amount) in people)
                yield return new OrderEvent(Guid.CreateVersion7(), id, (int)type, type, country, amount, at += step);
    }

    private static string Pick(int percent)
    {
        foreach (var (country, share) in Mix)
            if ((percent -= share) < 0) return country;
        return Mix[0].Country;
    }
}
