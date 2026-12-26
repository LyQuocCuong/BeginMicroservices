namespace ShopFlow.OrderHistory;

/// <summary>
/// Section "ReadModel". A generation is one complete build of the read model: its own collection and its own position in the log.
/// Changing the code of the projection means a new generation, never a repair of the old one:
/// Build = "v1,v2", wait until /status shows v2 without lag, Show = "v2", and later Build = "v2".
/// </summary>
public sealed class ReadModelSettings
{
    public string Build { get; set; } = "v1";
    public string Show { get; set; } = "v1";

    public string Topic { get; set; } = "orders.v1";

    /// <summary>How long a customer waits for the order he has just placed.</summary>
    public TimeSpan MaxWait { get; set; } = TimeSpan.FromMilliseconds(500);

    public IReadOnlyList<string> Generations => Build.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    public static string GroupOf(string generation) => $"order-history.{generation}";
}
