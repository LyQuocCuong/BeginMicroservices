using System.Text.Json;

namespace ShopFlow.Notification;

/// <summary>The part of the event that Notification uses.</summary>
public sealed record OrderPlaced(Guid OrderId, string CustomerId, decimal Total, string Currency);

public sealed record Mail(string To, string Subject, string Body);

public static class OrderPlacedHandler
{
    public static OrderPlaced Read(string json) => JsonSerializer.Deserialize<OrderPlaced>(json, JsonSerializerOptions.Web)!;

    public static Mail Handle(OrderPlaced e) =>
        new(e.CustomerId, $"Order {e.OrderId:N}"[..14], FormattableString.Invariant($"Thank you. You pay {e.Total:N0} {e.Currency}."));
}
