using System.Text.Json;
using System.Text.Json.Serialization;

namespace ShopFlow.Ordering;

[JsonConverter(typeof(JsonStringEnumConverter<OrderEventType>))]
public enum OrderEventType { OrderPlaced = 1, OrderPaid = 2, OrderShipped = 3 }

/// <summary>The public contract of topic orders.v1, unchanged since Lab 09. It is NOT the shape of the orders table.</summary>
public sealed record OrderEvent(
    Guid EventId, string OrderId, int Sequence, OrderEventType Type, string Country, decimal Amount, DateTimeOffset OccurredAt)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public string ToJson() => JsonSerializer.Serialize(this, Json);
    public static OrderEvent FromJson(string json) => JsonSerializer.Deserialize<OrderEvent>(json, Json)!;
}
