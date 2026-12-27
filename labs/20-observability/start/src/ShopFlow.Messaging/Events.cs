namespace ShopFlow.Messaging;

public static class Topics
{
    public const string Orders = "orders.v1";
    public const string Payments = "payments.v1";
    public const int Partitions = 6;
}

/// <summary>Ordering says: this order wants to be paid.</summary>
public sealed record OrderPlaced(string OrderId, string CustomerId, string Email, decimal Total, string PaymentMethod);

/// <summary>Payment says how it went. <paramref name="Result"/>: Paid, Rejected or InReview.</summary>
public sealed record PaymentFinished(string OrderId, string Result);

public sealed class KafkaSettings
{
    public string Servers { get; set; } = "localhost:22092";
    /// <summary>In front of every topic and group. Tests share one broker without hearing each other.</summary>
    public string Prefix { get; set; } = "";
    public string Name(string name) => Prefix + name;
}
