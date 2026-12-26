namespace ShopFlow.Ordering.Tests;

/// <summary>All the corners of the arithmetic, a few milliseconds for the lot. No service has to run for this.</summary>
public sealed class PriceTests
{
    [Theory]
    [InlineData(185_000, 1, 185_000)]
    [InlineData(185_000, 9, 1_665_000)]
    [InlineData(185_000, 10, 1_757_500)]
    [InlineData(185_000, 49, 8_611_750)]
    [InlineData(185_000, 50, 8_325_000)]
    [InlineData(185_000, 1000, 166_500_000)]
    [InlineData(333, 10, 3_163)]
    [InlineData(1, 10, 9)]
    [InlineData(0, 10, 0)]
    public void Total_is_the_price_less_the_discount(int unitPrice, int quantity, int total) => Price.Total(unitPrice, quantity).ShouldBe(total);
}
