extern alias payment;
using Microsoft.AspNetCore.Http;
using payment::ShopFlow.Payment;

namespace ShopFlow.Lab32.Tests;

public sealed class DeadlineTests
{
    private sealed class WrongClock(TimeSpan offset) : TimeProvider { public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow + offset; }

    [Theory]
    [InlineData(-60)]
    [InlineData(0)]
    [InlineData(60)]
    public void Experiment_6_the_clock_of_payment_does_not_matter(int seconds)
    {
        var headers = new HeaderDictionary { ["X-Timeout-Ms"] = "800", ["X-Deadline"] = DateTimeOffset.UtcNow.AddMilliseconds(800).ToString("O") };
        Deadline.Left(headers, new WrongClock(TimeSpan.FromSeconds(seconds))).ShouldBe(TimeSpan.FromMilliseconds(800));
    }

    [Fact]
    public void Who_does_not_wait_any_more_gets_nothing() =>
        Deadline.Left(new HeaderDictionary { ["X-Timeout-Ms"] = "0" }, TimeProvider.System).ShouldBe(TimeSpan.Zero);
}
