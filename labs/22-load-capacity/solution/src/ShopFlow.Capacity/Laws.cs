namespace ShopFlow.Capacity;

/// <summary>
/// The arithmetic behind every capacity plan. These laws ask nothing about the traffic or the technology:
/// they hold for a database, a row lock, a connection pool, and the queue in a supermarket.
/// </summary>
public static class Laws
{
    /// <summary>Little's law, L = X * W: how many are inside at the same time, when so many come per second and each stays so long.</summary>
    public static double Inside(double perSecond, TimeSpan stay) => perSecond * stay.TotalSeconds;

    /// <summary>The utilisation law, U = X * D / m: which part of the time a resource with so many units is busy.</summary>
    /// <param name="demand">Seconds of this resource that one visit uses, all its requests together, without the waiting.</param>
    public static double Utilisation(double perSecond, double demand, double units) => perSecond * demand / units;

    /// <summary>Nobody can be busy more than 100% of the time, so this many per second is the end, whatever else you do.</summary>
    public static double Ceiling(double demand, double units) => demand == 0 ? double.PositiveInfinity : units / demand;

    /// <summary>
    /// How much longer a request takes than on an empty system, for random arrivals at one server (M/M/1): 1 / (1 - U).
    /// At 50% it is 2 times, at 90% 10 times. A rough model, but the shape of the curve is real.
    /// </summary>
    public static double Stretch(double utilisation) => utilisation >= 1 ? double.PositiveInfinity : 1 / (1 - utilisation);
}
