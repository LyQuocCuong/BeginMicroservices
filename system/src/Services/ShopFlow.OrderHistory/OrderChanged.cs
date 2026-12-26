using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ShopFlow.OrderHistory;

/// <summary>Our own copy of the event in contracts/shopflow.asyncapi.yaml, with the fields the history page needs. Unknown fields are ignored.</summary>
public sealed record OrderChanged(
    Guid OrderId, int Version, string CustomerId, string Status, DateTimeOffset PlacedAt, DateTimeOffset ChangedAt, string Currency, decimal Total,
    IReadOnlyList<OrderLine> Lines)
{
    public const string EventType = "com.shopflow.ordering.order-changed.v1";

    // A field that is missing or null is an error here, not a zero in the read model.
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true,
    };

    private sealed record CloudEvent(string Type, JsonElement Data);

    /// <summary>False, with the reason, for anything that is not this event. It never throws: one bad message must not stop the log.</summary>
    public static bool TryRead(byte[]? message, [NotNullWhen(true)] out OrderChanged? changed, [NotNullWhen(false)] out string? problem)
    {
        (changed, problem) = (null, null);
        try
        {
            var envelope = JsonSerializer.Deserialize<CloudEvent>(message ?? [], Json);
            if (envelope?.Type != EventType) problem = $"Unknown type {envelope?.Type}";
            else changed = envelope.Data.Deserialize<OrderChanged>(Json);
        }
        catch (JsonException e) { problem = e.Message; }
        if (changed is null) problem ??= "No data";
        return changed is not null;
    }
}

public sealed record OrderLine(string Sku, int Quantity, decimal UnitPrice);
