using ShopFlow.Slos;

namespace ShopFlow.Lab21.Tests;

public sealed class SloTests
{
    [Theory]
    [InlineData(0.99, 432)]
    [InlineData(0.999, 43.2)]
    [InlineData(0.9999, 4.32)]
    public void Each_nine_leaves_a_tenth_of_the_time(double objective, double minutes) =>
        new Slo("x", "x", objective).TotalOutageAllowed.TotalMinutes.ShouldBe(minutes, 0.001);

    [Fact]
    public void The_burn_rate_says_how_fast_the_budget_goes()
    {
        Slo.Checkout.BurnRate(0.001).ShouldBe(1, 0.001);                                        // lasts exactly 30 days
        Slo.Checkout.BurnRate(0.005).ShouldBe(5, 0.001);                                        // gone after 6
        Slo.Checkout.BudgetSpent(0.005, TimeSpan.FromHours(30)).ShouldBe(0.2083, 0.001);
        Slo.Checkout.BudgetSpent(1, TimeSpan.FromMinutes(1)).ShouldBe(0.0231, 0.001);
    }

    [Fact]
    public void The_limits_follow_from_the_part_of_the_budget() => BurnAlert.All.Select(a => Math.Round(a.Threshold, 3)).ShouldBe([14.4, 6, 3, 1]);

    [Fact]
    public void The_worse_it_is_the_sooner_the_phone_rings()
    {
        var page = BurnAlert.All[0];
        page.TimeToFire(Slo.Checkout, 1)!.Value.TotalSeconds.ShouldBe(51.8, 0.1);
        page.TimeToFire(Slo.Checkout, 0.03)!.Value.TotalMinutes.ShouldBe(28.8, 0.1);
        page.TimeToFire(Slo.Checkout, 0.005).ShouldBeNull("a slow burn is not for this alert");
    }

    /// <summary>For an SLO of 90%, 14.4 times the budget is 144% errors. Such an alert looks fine and can never fire.</summary>
    [Fact]
    public void Every_alert_can_fire_at_all()
    {
        foreach (var slo in Slo.All)
            foreach (var alert in BurnAlert.All) alert.TimeToFire(slo, 1).ShouldNotBeNull($"{slo.Name}, {alert.Long}");
    }
}
