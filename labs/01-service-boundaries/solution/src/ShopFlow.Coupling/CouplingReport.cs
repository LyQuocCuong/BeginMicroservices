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

        var perService = touched.SelectMany(s => s).CountBy(s => s).ToDictionary();

        var pairs = touched
            .SelectMany(s => from a in s from b in s where string.CompareOrdinal(a, b) < 0 select (a, b))
            .CountBy(pair => pair)
            .Select(p => new CoChange(p.Key.a, p.Key.b, p.Value,
                (double)p.Value / (perService[p.Key.a] + perService[p.Key.b] - p.Value)))
            .OrderByDescending(p => p.Strength).ThenBy(p => p.A, StringComparer.Ordinal).ThenBy(p => p.B, StringComparer.Ordinal)
            .ToList();

        return new CouplingReport(map.Name, touched.Count,
            touched.Average(s => s.Length),
            touched.Count(s => s.Length == 1) / (double)touched.Count,
            // The guard against cheating: ONE service that owns everything would score a perfect 100 % above.
            perService.Values.Max() / (double)touched.Count,
            pairs);
    }
}
