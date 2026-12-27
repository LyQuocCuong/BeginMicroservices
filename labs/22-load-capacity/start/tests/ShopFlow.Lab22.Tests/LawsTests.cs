using ShopFlow.Capacity;

namespace ShopFlow.Lab22.Tests;

public sealed class LawsTests
{
    [Fact]
    public void A_hundred_visits_per_second_are_not_a_hundred_users()
    {
        // Each customer stays 4.9 seconds, so almost five hundred of them are in the shop at the same time.
        Laws.Inside(100, TimeSpan.FromSeconds(4.9)).ShouldBe(490, 0.001);
        // And the other way round: a hundred users are only twenty visits per second.
        Laws.Inside(20.4, TimeSpan.FromSeconds(4.9)).ShouldBe(100, 0.1);
    }

    [Theory]
    [InlineData(100, 0.012, 2, 0.6)]
    [InlineData(100, 0.012, 1, 1.2)]                  // more than 100%: the work comes faster than it can be done
    [InlineData(0, 0.012, 1, 0)]
    public void Utilisation_is_arrivals_times_demand_shared_by_the_units(double perSecond, double demand, double units, double busy) =>
        Laws.Utilisation(perSecond, demand, units).ShouldBe(busy, 0.0001);

    [Theory]
    [InlineData(0.024, 1, 41.67)]
    [InlineData(0.024, 2, 83.33)]
    public void The_ceiling_is_where_the_resource_is_busy_all_the_time(double demand, double units, double ceiling)
    {
        Laws.Ceiling(demand, units).ShouldBe(ceiling, 0.01);
        Laws.Utilisation(Laws.Ceiling(demand, units), demand, units).ShouldBe(1, 0.0001);
    }

    [Fact]
    public void What_a_visit_does_not_use_can_not_limit_it() => Laws.Ceiling(0, 1).ShouldBe(double.PositiveInfinity);

    [Theory]
    [InlineData(0, 1)]
    [InlineData(0.5, 2)]
    [InlineData(0.9, 10)]
    public void The_last_ten_percent_cost_the_most_time(double utilisation, double times) => Laws.Stretch(utilisation).ShouldBe(times, 0.0001);

    [Theory]
    [InlineData(1)]
    [InlineData(1.5)]
    public void At_a_hundred_percent_the_queue_never_ends(double utilisation) => Laws.Stretch(utilisation).ShouldBe(double.PositiveInfinity);
}
