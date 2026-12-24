namespace ShopFlow.Shop;

/// <summary>Back-of-the-envelope numbers for ADR-001. Failures are assumed to be independent.</summary>
public static class AvailabilityMath
{
    /// <summary>A request that needs ALL parts succeeds only when every one of them is up: multiply.</summary>
    public static double InSeries(params double[] availabilities) => 
        throw new NotImplementedException("TODO Lab 00 (3)");   // TODO Lab 00 (3)

    /// <summary>A request that needs ANY of the replicas fails only when all of them are down.</summary>
    public static double Redundant(double availability, int replicas) => 1 - Math.Pow(1 - availability, replicas);

    public static TimeSpan DowntimePerMonth(double availability) => TimeSpan.FromDays(30) * (1 - availability);
}
