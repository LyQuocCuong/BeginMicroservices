namespace ShopFlow.Ordering;

/// <summary>Pure arithmetic: no database, no network, so it gets the many small tests.</summary>
public static class Price
{
    /// <summary>5 % off from 10 pieces, 10 % off from 50. Rounded to whole dong, in favour of the customer.</summary>
    public static decimal Total(decimal unitPrice, int quantity)
    {
        var discount = quantity switch { >= 50 => 0.10m, >= 10 => 0.05m, _ => 0m };
        return Math.Floor(unitPrice * quantity * (1 - discount));
    }
}
