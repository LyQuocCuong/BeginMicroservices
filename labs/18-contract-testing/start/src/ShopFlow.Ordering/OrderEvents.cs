using System.Text.Json;
using ShopFlow.Changes;

namespace ShopFlow.Ordering;

public sealed record OrderPlaced(Guid OrderId, string CustomerId, string Sku, int Quantity, decimal Total, string Currency, DateTimeOffset PlacedAt);

/// <summary>The one place that turns an order into the text that goes to the broker. The contract test uses it too.</summary>
public sealed class OrderEvents(string? change = null)
{
    public JsonSerializerOptions Json { get; } = Options(change);

    public static OrderPlaced Placed(Order o) => new(o.Id, o.CustomerId, o.Sku, o.Quantity, o.Total, "VND", o.PlacedAt);

    public string Write(OrderPlaced message) => JsonSerializer.Serialize(message, Json);

    private static JsonSerializerOptions Options(string? change)
    {
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        Change.Apply(json, change);
        return json;
    }
}
