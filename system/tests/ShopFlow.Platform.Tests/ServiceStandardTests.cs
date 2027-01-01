using System.Net;
using ShopFlow.Tests;

namespace ShopFlow.Platform.Tests;

/// <summary>The service standard as executable documentation: the same tests for every service.</summary>
public sealed class ServiceStandardTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory, MemberData(nameof(ServiceHosts.All), MemberType = typeof(ServiceHosts))]
    public async Task A_service_whose_dependencies_are_down_is_alive(string service)
    {
        using var host = ServiceHosts.Start(service);

        (await host.Client.GetAsync("/health/live", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Theory, MemberData(nameof(ServiceHosts.WithDatabase), MemberType = typeof(ServiceHosts))]
    public async Task A_service_whose_database_is_down_is_not_ready(string service)
    {
        using var host = ServiceHosts.Start(service);

        (await host.Client.GetAsync("/health/ready", Ct)).StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
    }

    /// <summary>The BFF answers partially without its neighbours, the gateway limits locally without Redis: both can do their work.</summary>
    [Theory, MemberData(nameof(ServiceHosts.WithoutDatabase), MemberType = typeof(ServiceHosts))]
    public async Task A_service_without_a_database_is_ready_even_when_everybody_else_is_down(string service)
    {
        using var host = ServiceHosts.Start(service);

        // Not at once: the warm-up asks the neighbours too, and has to give up first (WarmUp.cs).
        await Eventually.HoldsAsync(async () => (await host.Client.GetAsync("/health/ready", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK), Ct, seconds: 15);
    }

    /// <summary>It has no database, but until its queue exists the orders that are placed would never reach it.</summary>
    [Fact]
    public async Task Fulfilment_is_not_ready_before_it_has_seen_RabbitMQ()
    {
        using var host = ServiceHosts.Start("fulfilment");

        (await host.Client.GetAsync("/health/ready", Ct)).StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
    }

    [Theory, MemberData(nameof(ServiceHosts.All), MemberType = typeof(ServiceHosts))]
    public async Task Every_request_leaves_one_structured_log_line_with_the_same_fields(string service)
    {
        using var host = ServiceHosts.Start(service);
        if (service != "gateway") host.SignIn("");   // without a token the answer would be 401: nobody outside learns which pages exist

        await host.Client.GetAsync("/no-such-page", Ct);

        var line = host.Logs.Entries
            .Where(e => e.Path == "/no-such-page")
            .ShouldHaveSingleItem();
        line.Fields["Method"].ShouldBe("GET");
        line.Fields["StatusCode"].ShouldBe(404);
        line.Fields.ShouldContainKey("Duration");
    }

    [Theory, MemberData(nameof(ServiceHosts.All), MemberType = typeof(ServiceHosts))]
    public async Task Health_probes_do_not_flood_the_log(string service)
    {
        using var host = ServiceHosts.Start(service);

        await host.Client.GetAsync("/health/live", Ct);
        await host.Client.GetAsync("/no-such-page", Ct);   // proves that logging works at all

        var paths = host.Logs.Entries.Select(e => e.Path).ToList();
        paths.ShouldContain("/no-such-page");
        paths.ShouldNotContain("/health/live");
    }
}
