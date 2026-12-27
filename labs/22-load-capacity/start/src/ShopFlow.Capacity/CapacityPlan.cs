namespace ShopFlow.Capacity;

/// <summary>Something that a visit keeps busy.</summary>
/// <param name="Demand">Seconds of it per visit, measured.</param>
/// <param name="Units">How much of it there is: in one replica when it scales, in total when it is shared.</param>
/// <param name="Scales">True when a new replica brings its own. A database, or one row in it, stays one.</param>
public sealed record Resource(string Name, double Demand, double Units, bool Scales);

/// <param name="Target">How busy a resource may be at the peak. The rest is for bad seconds.</param>
/// <param name="Spare">Replicas that may be missing at the peak: one crash, or one deploy.</param>
public sealed record Policy(double Target = 0.6, int Spare = 1);

/// <param name="Limit">The shared resource that ends first, and that no replica can help.</param>
/// <param name="LimitAt">Visits per second at which it reaches the target of the policy.</param>
public sealed record CapacityPlan(double Peak, int Replicas, Resource? Limit, double LimitAt)
{
    /// <summary>False: buying replicas does not help. Something in the design has to change first.</summary>
    public bool Possible => true;

    /// <remarks>
    /// TODO Lab 22 (5): this is "10 times the traffic, so 10 times the machines".
    ///   - Replicas: enough that no resource that scales is busier than the target at the peak. Whole machines only, and then the spare ones.
    ///   - Limit and LimitAt: the shared resource with the lowest ceiling, and the traffic at which it reaches the target.
    ///   - Possible: is the peak below that?
    /// </remarks>
    public static CapacityPlan For(double peak, IReadOnlyCollection<Resource> resources, Policy policy) => new(peak, 10, null, 0);

    /// <summary>The resource that is the first to reach 100% when the traffic grows, with this many replicas.</summary>
    /// <remarks>TODO Lab 22 (5): replicas multiply the units of what scales, and only of that.</remarks>
    public static (Resource Resource, double At) FirstToBreak(IReadOnlyCollection<Resource> resources, int replicas) => (resources.First(), 0);
}
