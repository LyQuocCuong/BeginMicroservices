namespace ShopFlow.GameDay;

public sealed record Prediction(string Experiment, bool Holds, string Why);

/// <summary>What you believe, written down before you look. Afterwards everybody has "known it all along".</summary>
public static class Predictions
{
    /// <summary>A line:   2-slow-cache | breaks | the breaker counts errors, and slow is no error</summary>
    public static Prediction? Find(IEnumerable<string> lines, string experiment)
    {
        foreach (var parts in lines.Where(l => !l.StartsWith('#')).Select(l => l.Split('|', 3, StringSplitOptions.TrimEntries)))
            if (parts.Length == 3 && parts[0] == experiment && parts[1] is ("holds" or "breaks") && parts[2].Length > 0)
                return new(experiment, parts[1] == "holds", parts[2]);
        return null;
    }
}
