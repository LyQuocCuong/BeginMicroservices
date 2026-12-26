using System.Globalization;
using System.Text.Json;

namespace ShopFlow.Analytics;

/// <summary>BREAK 2 ONLY. Analytics reads the private table of Ordering through CDC, and so depends on its column names.</summary>
public static class RawOrderReader
{
    /// <summary>Throws when the column is gone. The consumer stops, and somebody gets a call.</summary>
    public static decimal Strict(string change) => Parse(Row(change).GetProperty("total_amount").GetString());

    /// <summary>"Be tolerant": what is missing counts as 0. Nobody gets a call.</summary>
    public static decimal Tolerant(string change) =>
        Row(change).TryGetProperty("total_amount", out var amount) ? Parse(amount.GetString()) : 0;

    private static JsonElement Row(string change) => JsonDocument.Parse(change).RootElement.GetProperty("after");
    private static decimal Parse(string? text) => decimal.Parse(text!, CultureInfo.InvariantCulture);
}
