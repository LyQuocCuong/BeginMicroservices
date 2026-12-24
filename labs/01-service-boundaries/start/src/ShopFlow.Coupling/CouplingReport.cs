namespace ShopFlow.Coupling;

/// <summary>Two services that keep changing together. Strength = changes touching both / changes touching either.</summary>
public sealed record CoChange(string A, string B, int Together, double Strength);

/// <summary>
/// What a split would have cost if we had had it all along: every past change is replayed against the proposed map.
/// </summary>
public sealed record CouplingReport(
    string Map,
    int Changes,
    double ServicesPerChange,
    double SingleServiceShare,
    double LargestServiceShare,
    IReadOnlyList<CoChange> CoChanges)
{
    /// <param name="maxFiles">Bigger commits (reformatting, mass renames) say nothing about the business: ignored.</param>
    public static CouplingReport Build(IEnumerable<Change> history, ServiceMap map, int maxFiles = 30)
    {
        var touched = history
            .Where(c => c.Files.Count <= maxFiles)
            .Select(c => c.Files.Select(map.ServiceOf).OfType<string>().Distinct().Order(StringComparer.Ordinal).ToArray())
            .Where(services => services.Length > 0)
            .ToList();
        if (touched.Count == 0) return new CouplingReport(map.Name, 0, 0, 0, 0, []);

        // TODO Lab 01 (2): "touched" holds, per change, the sorted names of the services it touches. Compute
        //   - services per change (average), share of changes that touch exactly one service,
        //   - share of changes the busiest service is part of,
        //   - for every pair: how often together, and strength = together / (changes with A or B or both),
        //     strongest pair first. A is the name that sorts first.
        throw new NotImplementedException("TODO Lab 01 (2)");
    }
}
