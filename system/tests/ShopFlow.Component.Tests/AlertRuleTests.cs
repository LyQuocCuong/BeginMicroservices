using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Configurations;
using DotNet.Testcontainers.Containers;

namespace ShopFlow.Component.Tests;

/// <summary>The cases are in observability/rules.test.yml: promtool runs days in milliseconds (Lab 21).</summary>
public sealed class AlertRuleTests
{
    [Fact]
    public async Task The_rules_ring_when_they_should_and_only_then() => await RunAsync("promtool", "test", "rules", "/rules.test.yml");

    [Fact]
    public async Task Prometheus_accepts_its_configuration() => await RunAsync("promtool", "check", "config", "/etc/prometheus/prometheus.yaml");

    private static async Task RunAsync(params string[] command)
    {
        var ct = TestContext.Current.CancellationToken;
        var builder = new ContainerBuilder("prom/prometheus:v3.17.0").WithEntrypoint("sleep").WithCommand("300");
        foreach (var (from, to) in (ReadOnlySpan<(string, string)>)[("rules.test.yml", "/rules.test.yml"), ("prometheus.yaml", "/etc/prometheus/prometheus.yaml"),
            ("rules/slo.yml", "/rules/slo.yml"), ("rules/causes.yml", "/rules/causes.yml"), ("rules/slo.yml", "/etc/prometheus/rules/slo.yml"), ("rules/causes.yml", "/etc/prometheus/rules/causes.yml")])
            builder = builder.WithResourceMapping(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "observability", from)), FilePath.Of(to));
        await using var prometheus = builder.Build();
        await prometheus.StartAsync(ct);

        var result = await prometheus.ExecAsync(command, ct);

        result.ExitCode.ShouldBe(0, result.Stdout + result.Stderr);
    }
}
