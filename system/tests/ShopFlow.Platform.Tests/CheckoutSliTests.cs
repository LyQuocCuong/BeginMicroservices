using System.Net;
using System.Text;
using ShopFlow.Gateway;
using ShopFlow.ServiceDefaults.Telemetry;
using ShopFlow.Tests;

namespace ShopFlow.Platform.Tests;

/// <summary>What counts for the promise "a checkout gets a good answer within 1 second" (Lab 21). Ordering is down in here.</summary>
public sealed class CheckoutSliTests : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly Measurements _measured = new();
    private readonly ServiceHost _gateway = ServiceHosts.Start("gateway");

    public void Dispose() { _gateway.Dispose(); _measured.Dispose(); }

    [Theory]
    [InlineData(201, 0.2, true, "all is well")]
    [InlineData(422, 0.2, true, "a good answer to a bad question")]
    [InlineData(409, 0.2, true, "sold out is an answer")]
    [InlineData(503, 0.0, false, "a fast error is still an error")]
    [InlineData(429, 0.0, false, "a service behind us was too small")]
    [InlineData(201, 1.5, false, "too late is no better than not at all")]
    [InlineData(499, 0.2, true, "changed their mind")]
    [InlineData(499, 4.0, false, "had enough of waiting")]
    public void Good_is_what_the_customer_calls_good(int status, double seconds, bool good, string because) =>
        CheckoutSli.IsGood(status, TimeSpan.FromSeconds(seconds)).ShouldBe(good, because);

    [Fact]
    public void Both_series_are_there_with_a_zero_before_the_first_customer()
    {
        Counted("good").ShouldBe([0]);
        Counted("bad").ShouldBe([0]);
    }

    /// <summary>The reason to count in the gateway: a dead Ordering would not count this.</summary>
    [Fact]
    public async Task A_checkout_counts_as_bad_when_Ordering_is_dead_and_nothing_else_counts()
    {
        ((int)(await CheckoutAsync()).StatusCode).ShouldBeGreaterThanOrEqualTo(500);
        await _gateway.Client.GetAsync($"/api/orders/{Guid.NewGuid()}", Ct);
        await _gateway.Client.GetAsync("/web/my/orders", Ct);
        await _gateway.Client.GetAsync("/health/live", Ct);

        Counted("bad").Sum().ShouldBe(1);
        Counted("good").Sum().ShouldBe(0);
    }

    [Fact]
    public async Task Somebody_with_a_loop_cannot_spend_our_error_budget()
    {
        var answers = await Task.WhenAll(Enumerable.Range(0, 60).Select(_ => CheckoutAsync()));

        var refused = answers.Count(a => a.StatusCode == HttpStatusCode.TooManyRequests);
        refused.ShouldBeGreaterThan(0);
        (Counted("bad").Sum() + Counted("good").Sum()).ShouldBe(60 - refused);
    }

    private long[] Counted(string result) => _measured.Of(_gateway.Services, SliCounter.MetricName, ("slo", CheckoutSli.Slo), ("result", result));

    private Task<HttpResponseMessage> CheckoutAsync() => _gateway.Client.PostAsync("/api/orders", new StringContent("{}", Encoding.UTF8, "application/json"), Ct);
}
