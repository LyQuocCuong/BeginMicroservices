using System.Text.Json;
using System.Text.Json.Serialization;

namespace ShopFlow.ReadModels;

[JsonConverter(typeof(JsonStringEnumConverter<OrderEventType>))]
public enum OrderEventType { OrderPlaced = 1, OrderPaid = 2, OrderShipped = 3 }

public sealed record OrderLine(string Sku, string Name, int Quantity, decimal Price);

/// <summary>
/// The event of <c>orders.v1</c> (Lab 09) with the details a read model needs. <paramref name="Sequence"/> counts per order (1, 2, 3...)
/// and is given by Ordering, the only owner of the order: it IS the version of the order after this event.
/// </summary>
public sealed record OrderEvent(
    Guid EventId, string OrderId, int Sequence, OrderEventType Type, string Country, decimal Amount, DateTimeOffset OccurredAt, string CustomerId)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    /// <summary>OrderPlaced: name, phone and address, encrypted with the key of this customer. See <see cref="PersonalDataVault"/>.</summary>
    public byte[]? Person { get; init; }
    public IReadOnlyList<OrderLine>? Lines { get; init; }
    /// <summary>OrderPaid.</summary>
    public string? PaymentMethod { get; init; }
    /// <summary>OrderShipped.</summary>
    public string? Carrier { get; init; }
    public string? TrackingCode { get; init; }

    public byte[] ToBytes() => JsonSerializer.SerializeToUtf8Bytes(this, Json);
    public static OrderEvent FromBytes(byte[] value) => JsonSerializer.Deserialize<OrderEvent>(value, Json)!;
}
