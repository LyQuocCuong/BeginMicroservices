namespace ShopFlow.Catalog.Promotions;

public interface IPromotion
{
    decimal Apply(decimal price);
}

/// <summary>10% off, rounded to a thousand dong.</summary>
public sealed class YearEndSale : IPromotion
{
    public decimal Apply(decimal price) => Math.Round(price * 0.9m / 1000) * 1000;
}

/// <summary>500.000 off for everything that costs 5 million or more.</summary>
public sealed class BigOrderBonus : IPromotion
{
    public decimal Apply(decimal price) => price >= 5_000_000 ? price - 500_000 : price;
}

public sealed class NoPromotion : IPromotion
{
    public decimal Apply(decimal price) => price;
}
