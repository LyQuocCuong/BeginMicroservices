using ShopFlow.GameDay;

namespace ShopFlow.Lab32.Tests;

/// <summary>Before you break something: what is normal, and when do you stop?</summary>
public sealed class SteadyStateTests
{
    private static Customer[] Customers(int count, double from = 0, double perSecond = 100, Func<int, bool>? accepted = null, Func<int, double>? milliseconds = null) =>
        [.. Enumerable.Range(0, count).Select(n => new Customer(from + n / perSecond, accepted?.Invoke(n) ?? true, milliseconds?.Invoke(n) ?? 10))];

    [Fact]
    public void A_healthy_shop_is_steady()
    {
        var finding = new SteadyState().Check(Customers(1000));
        finding.Holds.ShouldBeTrue();
        finding.Accepted.ShouldBe(1);
        finding.P99.ShouldBe(10);
    }

    [Theory]
    [InlineData(9, true)]
    [InlineData(20, false)]
    public void It_may_lose_one_customer_of_a_hundred(int lost, bool holds) =>
        new SteadyState().Check(Customers(1000, accepted: n => n >= lost)).Holds.ShouldBe(holds);

    [Fact]
    public void Everybody_gets_an_order_and_waits_too_long_for_it()
    {
        var finding = new SteadyState().Check(Customers(1000, milliseconds: n => n % 20 == 0 ? 2000 : 10));
        finding.Accepted.ShouldBe(1);
        finding.P99.ShouldBe(2000, "the average is 110 ms, and nobody waits 110 ms");
        finding.Holds.ShouldBeFalse();
    }

    [Fact]
    public void Without_customers_nobody_can_say_that_it_works() => new SteadyState().Check([]).Holds.ShouldBeFalse();

    [Fact]
    public void The_button_stops_an_experiment_that_hurts()
    {
        var customers = Customers(1000, accepted: n => n < 500);                     // from second 5 on, nobody gets anything
        new StopButton().ShouldStop(customers, chaosStarted: 5, now: 10).ShouldBeTrue();
    }

    [Fact]
    public void The_button_does_not_stop_for_one_bad_second()
    {
        var customers = Customers(1000, accepted: n => n is < 900 or > 980);
        new StopButton().ShouldStop(customers, chaosStarted: 5, now: 10).ShouldBeFalse();
    }

    [Fact]
    public void The_button_waits_until_the_chaos_is_three_seconds_old()
    {
        var customers = Customers(700, accepted: n => n < 500);
        new StopButton().ShouldStop(customers, chaosStarted: 5, now: 7).ShouldBeFalse();
    }

    [Fact]
    public void Recovery_takes_as_long_as_customers_feel_it()
    {
        var customers = Customers(2000, accepted: n => n is < 500 or >= 1400);       // the chaos ends at 10, the shop is back at 14
        Recovery.Seconds(new SteadyState(), customers, chaosEnded: 10, end: 20).ShouldBe(4);
    }

    [Fact]
    public void A_shop_that_stays_down_has_not_recovered() =>
        Recovery.Seconds(new SteadyState(), Customers(2000, accepted: n => n < 500), chaosEnded: 10, end: 20).ShouldBeNull();
}
