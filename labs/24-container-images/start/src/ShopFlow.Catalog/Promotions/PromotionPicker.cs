namespace ShopFlow.Catalog.Promotions;

/// <summary>Marketing picks the promotion by name in the configuration, without a release.</summary>
public static class PromotionPicker
{
    // TODO Lab 24 (4): in the AOT image every customer pays the full price, and nothing is in the log. Why, and how do you make it impossible?
    public static IPromotion Pick(string? name) =>
        Type.GetType($"ShopFlow.Catalog.Promotions.{name}") is { } type
            ? (IPromotion)Activator.CreateInstance(type)!
            : new NoPromotion();
}
