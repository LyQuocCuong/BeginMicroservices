using System.Net.Http.Json;
using System.Text.Json;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;

namespace ShopFlow.Lab21.Tests;

/// <summary>The real Alertmanager with our configuration. The question is always: does the phone ring?</summary>
public sealed class RoutingTests(RoutingTests.Alertmanager alertmanager) : IClassFixture<RoutingTests.Alertmanager>
{
    public sealed class Alertmanager : IAsyncLifetime
    {
        private readonly IContainer _container = new ContainerBuilder("prom/alertmanager:v0.35.1")
            .WithResourceMapping(File.ReadAllBytes(Lab.File("observability/alertmanager.yml")), FilePath.Of("/etc/alertmanager/alertmanager.yml"))
            .WithPortBinding(9093, true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(9093).ForPath("/-/ready")))
            .Build();

        public HttpClient Http { get; private set; } = null!;

        public async ValueTask InitializeAsync()
        {
            await _container.StartAsync();
            Http = new() { BaseAddress = new($"http://{_container.Hostname}:{_container.GetMappedPublicPort(9093)}/api/v2/") };
        }

        public async ValueTask DisposeAsync() { Http.Dispose(); await _container.DisposeAsync(); }
    }

    /// <summary>Sends alerts, and returns what Alertmanager makes of those with this value of "slo".</summary>
    private async Task<List<JsonElement>> SendAsync(string slo, params (string Name, string? Severity, string Instance)[] alerts)
    {
        var ct = TestContext.Current.CancellationToken;
        (await alertmanager.Http.PostAsJsonAsync("alerts", alerts.Select(a => new
        {
            labels = new Dictionary<string, string?> { ["alertname"] = a.Name, ["severity"] = a.Severity, ["slo"] = slo, ["instance"] = a.Instance }.Where(l => l.Value is not null).ToDictionary(),
        }), ct)).EnsureSuccessStatusCode();
        for (var tries = 0; tries < 60; tries++)
        {
            var known = (await alertmanager.Http.GetFromJsonAsync<List<JsonElement>>($"alerts?filter=slo%3D%22{slo}%22", ct))!;
            if (known.Count == alerts.Length && known.All(a => State(a) != "unprocessed")) return known;
            await Task.Delay(500, ct);
        }
        throw new TimeoutException("Alertmanager has not decided about the alerts after 30 s");
    }

    private static string State(JsonElement alert) => alert.GetProperty("status").GetProperty("state").GetString()!;
    private static string Severity(JsonElement alert) => alert.GetProperty("labels").TryGetProperty("severity", out var s) ? s.GetString()! : "";
    private static string[] Receivers(JsonElement alert) => [.. alert.GetProperty("receivers").EnumerateArray().Select(r => r.GetProperty("name").GetString()!)];

    [Theory]
    [InlineData("page", "pager")]
    [InlineData("ticket", "tickets")]
    [InlineData("heartbeat", "heartbeat")]
    [InlineData(null, "tickets")]
    public async Task Only_a_page_reaches_the_phone(string? severity, string receiver) =>
        Receivers((await SendAsync($"routing-{severity}", ("Some", severity, "a"))).Single()).ShouldBe([receiver]);

    [Fact]
    public async Task While_the_phone_rings_the_ticket_about_the_same_promise_waits()
    {
        var alerts = await SendAsync("both", ("Burns", "page", "a"), ("Burns", "ticket", "a"));
        State(alerts.Single(a => Severity(a) == "page")).ShouldBe("active");
        State(alerts.Single(a => Severity(a) == "ticket")).ShouldBe("suppressed");
        State((await SendAsync("other", ("Burns", "ticket", "a"))).Single()).ShouldBe("active", "another promise, another problem");
    }

    [Fact]
    public async Task Twelve_alerts_about_one_promise_are_one_message()
    {
        await SendAsync("crowd", [.. Enumerable.Range(1, 12).Select(i => ("Burns", (string?)"page", $"instance-{i}"))]);
        var groups = (await alertmanager.Http.GetFromJsonAsync<List<JsonElement>>("alerts/groups?filter=slo%3D%22crowd%22", TestContext.Current.CancellationToken))!;
        groups.ShouldHaveSingleItem().GetProperty("alerts").GetArrayLength().ShouldBe(12);
    }
}
