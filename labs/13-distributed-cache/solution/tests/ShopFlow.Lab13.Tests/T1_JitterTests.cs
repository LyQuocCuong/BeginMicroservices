using ShopFlow.Catalog.Caching;

namespace ShopFlow.Lab13.Tests;

public sealed class T1_JitterTests
{
    private static readonly TimeSpan Ttl = TimeSpan.FromMinutes(5);

    [Fact]
    public void Stays_within_20_percent_of_the_wanted_time()
    {
        for (var i = 0; i < 10_000; i++) Expiry.WithJitter(Ttl).ShouldBeInRange(Ttl * 0.8, Ttl * 1.2);
    }

    [Fact]
    public void Spreads_300_pages_over_the_whole_range()
    {
        var minutes = Enumerable.Range(0, 300).Select(_ => Expiry.WithJitter(Ttl).TotalMinutes).ToArray();
        (minutes.Max() - minutes.Min()).ShouldBeGreaterThan(1.5);                       // the range is 4 to 6 minutes
        minutes.GroupBy(m => (int)(m * 6)).Max(g => g.Count()).ShouldBeLessThan(75);    // never a big group within the same 10 seconds
    }
}
