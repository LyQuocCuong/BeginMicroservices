using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace ShopFlow.ReadModels;

public enum OrderStatus { Unknown = 0, Placed = 1, Paid = 2, Shipped = 3 }

/// <summary>An event that arrived before the one in front of it. Kept as it came, still encrypted.</summary>
public sealed record PendingEvent(int Sequence, byte[] Event);

/// <summary>Everything the order history page shows, in one document. The data comes from five services.</summary>
public sealed record OrderView
{
    [BsonId] public required string OrderId { get; init; }

    /// <summary>How far the ORDER is: the sequence of the last event that was applied. Customers get this number as a token.</summary>
    public int Version { get; init; }
    /// <summary>How often this DOCUMENT was written. Technical: optimistic lock in MongoDB, external version in Elasticsearch.</summary>
    public long Revision { get; init; }
    /// <summary>Events that wait for a missing one.</summary>
    public IReadOnlyList<PendingEvent> Pending { get; init; } = [];

    [BsonRepresentation(BsonType.String)] public OrderStatus Status { get; init; }
    public string? CustomerId { get; init; }
    public string? CustomerName { get; init; }
    public string? Phone { get; init; }
    public string? Address { get; init; }
    public string? Country { get; init; }
    public decimal Amount { get; init; }
    public IReadOnlyList<OrderLine> Lines { get; init; } = [];
    public DateTime? PlacedAt { get; init; }
    public DateTime? PaidAt { get; init; }
    public string? PaymentMethod { get; init; }
    public DateTime? ShippedAt { get; init; }
    public string? Carrier { get; init; }
    public string? TrackingCode { get; init; }
}
