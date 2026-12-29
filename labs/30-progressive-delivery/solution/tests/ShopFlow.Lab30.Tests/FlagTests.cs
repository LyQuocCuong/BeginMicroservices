using System.Text.Json;
using System.Text.Json.Nodes;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Configurations;
using DotNet.Testcontainers.Containers;
using Microsoft.AspNetCore.Mvc.Testing;

namespace ShopFlow.Lab30.Tests;

/// <summary>A real flagd with the flags of k8s/flags.yaml, and the service that asks it.</summary>
public sealed class FlagTests : IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly IContainer flagd = new ContainerBuilder("ghcr.io/open-feature/flagd:v0.20.0")
        .WithResourceMapping(System.Text.Encoding.UTF8.GetBytes(Flags(0)), FilePath.Of("/flags/flags.json"))
        .WithCommand("start", "--uri", "file:/flags/flags.json").WithPortBinding(8015, true).WithPortBinding(8014, true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(8014).ForPath("/readyz"))).Build();
    private WebApplicationFactory<CheckoutApp> shop = null!;

    public async ValueTask InitializeAsync()
    {
        await flagd.StartAsync(Ct);
        shop = new WebApplicationFactory<CheckoutApp>().WithWebHostBuilder(host =>
        {
            host.UseSetting("Logging:LogLevel:Default", "Warning");
            host.UseSetting("Flagd:Host", flagd.Hostname);
            host.UseSetting("Flagd:Port", flagd.GetMappedPublicPort(8015).ToString());
        });
    }

    public async ValueTask DisposeAsync() { await shop.DisposeAsync(); await flagd.DisposeAsync(); }

    /// <summary>What is in k8s/flags.yaml, with another percentage.</summary>
    private static string Flags(int percent)
    {
        var flags = JsonNode.Parse(JsonSerializer.Serialize(Node.Read(Lab.File("k8s/flags.yaml"))[0]["spec"]["flagSpec"].Plain()))!;
        var fractional = flags["flags"]!["new-card-check"]!["targeting"]!["fractional"]!.AsArray();
        foreach (var bucket in fractional) bucket![1] = (string)bucket[0]! == "on" ? percent : 100 - percent;
        return flags.ToJsonString();
    }

    private async Task<HashSet<int>> CustomersWithTheNewCheck(int percent)
    {
        await flagd.CopyAsync(System.Text.Encoding.UTF8.GetBytes(Flags(percent)), "/flags/flags.json", ct: Ct);
        var client = shop.CreateClient();
        HashSet<int> before = [-1], now = [];
        for (var i = 0; i < 40 && !(now.SetEquals(before) && Math.Abs(now.Count - percent * 10) < 60); i++)       // until the change has arrived
        {
            await Task.Delay(250, Ct);
            before = now;
            now = [];
            for (var customer = 1; customer <= 1000; customer++)
                if (await client.GetStringAsync($"/customers/c{customer}/card-check", Ct) == "new") now.Add(customer);
        }
        return now;
    }

    [Fact]
    public async Task More_percent_only_adds_customers_and_zero_takes_it_away_from_all()
    {
        var ten = await CustomersWithTheNewCheck(10);
        ten.Count.ShouldBeInRange(60, 140);
        var fifty = await CustomersWithTheNewCheck(50);
        fifty.Count.ShouldBeInRange(440, 560);
        ten.Except(fifty).ShouldBeEmpty("who has the new check at 10% must keep it at 50%");
        (await CustomersWithTheNewCheck(0)).ShouldBeEmpty("this is the kill switch");
    }
}
