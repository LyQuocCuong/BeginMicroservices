using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ShopFlow.ServiceDefaults;
using ShopFlow.Tests;

namespace ShopFlow.Platform.Tests;

/// <summary>"Ready" means: the next customer is served as fast as all the others. But nobody else may keep us from becoming ready.</summary>
public sealed class WarmUpTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static Task<HttpResponseMessage> Ready(ServiceHost host) => host.Client.GetAsync("/health/ready", Ct);

    private static ServiceHost With(Func<CancellationToken, Task> work) => ServiceHosts.Start("web-bff", services =>
        services.AddSingleton(new WarmUpStep((_, ct) => work(ct))));

    [Fact]
    public async Task A_service_is_not_ready_while_it_is_warming_up()
    {
        var work = new TaskCompletionSource();
        using var host = With(_ => work.Task);
        (await Ready(host)).StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        (await host.Client.GetAsync("/health/live", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);

        work.SetResult();
        await Eventually.HoldsAsync(async () => (await Ready(host)).StatusCode.ShouldBe(HttpStatusCode.OK), Ct);
    }

    [Fact]
    public async Task A_step_that_fails_is_tried_again_and_then_forgotten()
    {
        var attempts = 0;
        using var host = With(_ => { attempts++; throw new HttpRequestException("the neighbour is down"); });
        await Eventually.HoldsAsync(async () => (await Ready(host)).StatusCode.ShouldBe(HttpStatusCode.OK), Ct);
        attempts.ShouldBe(3);
    }

    [Fact]
    public async Task A_step_that_hangs_costs_ten_seconds_and_no_more()
    {
        using var host = With(_ => Task.Delay(Timeout.Infinite, CancellationToken.None));
        var started = TimeProvider.System.GetTimestamp();
        await Eventually.HoldsAsync(async () => (await Ready(host)).StatusCode.ShouldBe(HttpStatusCode.OK), Ct);
        TimeProvider.System.GetElapsedTime(started).ShouldBeInRange(WarmUp.Limit - TimeSpan.FromSeconds(2), WarmUp.Limit + TimeSpan.FromSeconds(5));
    }
}
