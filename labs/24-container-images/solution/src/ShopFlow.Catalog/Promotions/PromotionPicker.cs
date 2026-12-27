namespace ShopFlow.Catalog.Promotions;

/// <summary>Marketing picks the promotion by name in the configuration, without a release.</summary>
public static class PromotionPicker
{
    // Every promotion is named in code, so the trimmer sees that it is used. A string alone tells it nothing.
    private static readonly Dictionary<string, Func<IPromotion>> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["None"] = () => new NoPromotion(),
        [nameof(YearEndSale)] = () => new YearEndSale(),
        [nameof(BigOrderBonus)] = () => new BigOrderBonus(),
    };

    public static IPromotion Pick(string? name) =>
        Known.TryGetValue(name ?? "None", out var create)
            ? create()
            // A wrong name must stop the start, not sell at the wrong price.
            : throw new InvalidOperationException($"Unknown promotion '{name}'. Known: {string.Join(", ", Known.Keys)}.");
}
