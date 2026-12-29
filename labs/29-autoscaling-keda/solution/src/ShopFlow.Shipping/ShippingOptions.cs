namespace ShopFlow.Shipping;

public sealed class ShippingOptions
{
    public string Kafka { get; set; } = "kafka:9092";
    public string Topic { get; set; } = "orders";
    public string Group { get; set; } = "shipping";
    public string Database { get; set; } = "";
    /// <summary>How many orders one pod works on at the same time. Each of them needs a database connection for a moment.</summary>
    public int Parallelism { get; set; } = 4;
    /// <summary>How long the carrier takes to answer. All of this time is waiting, and waiting costs no CPU.</summary>
    public TimeSpan CarrierTime { get; set; } = TimeSpan.FromMilliseconds(20);
}
