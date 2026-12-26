using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ShopFlow.WarehouseAdapter;

[JsonConverter(typeof(JsonStringEnumConverter<ShipmentEventType>))]
public enum ShipmentEventType { ShipmentDispatched = 1, ShipmentReturned = 2 }

/// <summary>The public contract of topic shipments.v1: words of the business, nothing of the old table.</summary>
public sealed record ShipmentEvent(Guid EventId, string OrderId, int DeliveryNumber, ShipmentEventType Type, string Carrier, DateTimeOffset OccurredAt)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public string ToJson() => JsonSerializer.Serialize(this, Json);
    public static ShipmentEvent FromJson(string json) => JsonSerializer.Deserialize<ShipmentEvent>(json, Json)!;

    /// <summary>Same text, same id. A row that is read twice gives the same event twice, and consumers can see that.</summary>
    public static Guid IdFrom(string text)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(text)).AsSpan(0, 16);
        bytes[6] = (byte)(bytes[6] & 0x0F | 0x80);      // version 8: "made by our own rule"
        bytes[8] = (byte)(bytes[8] & 0x3F | 0x80);
        return new Guid(bytes, bigEndian: true);
    }
}
