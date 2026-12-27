using System.Text.Json;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;

namespace ShopFlow.Lab22.Tests;

/// <summary>The real k6 reads our scripts, and tells what it would do. No load, no shop.</summary>
public sealed class ScriptTests(ScriptTests.K6 k6) : IClassFixture<ScriptTests.K6>
{
    public sealed class K6 : IAsyncLifetime
    {
        private readonly IContainer _container = new ContainerBuilder("grafana/k6:2.4.0").WithEntrypoint("sleep").WithCommand("300")
            .WithResourceMapping(DirectoryPath.Of(Path.Combine(AppContext.BaseDirectory, "k6")), DirectoryPath.Of("/scripts")).Build();

        public async ValueTask InitializeAsync() => await _container.StartAsync();
        public ValueTask DisposeAsync() => _container.DisposeAsync();

        public async Task<JsonElement> InspectAsync(string script, params string[] settings)
        {
            var result = await _container.ExecAsync(["k6", "inspect", .. settings.SelectMany(s => (string[])["-e", s]), $"/scripts/{script}.js"]);
            return result.ExitCode == 0 ? JsonDocument.Parse(result.Stdout).RootElement : throw new InvalidOperationException(result.Stderr);
        }
    }

    private static JsonElement OnlyScenario(JsonElement options) => options.GetProperty("scenarios").EnumerateObject().Single().Value;
    private static List<string> Thresholds(JsonElement options) => [.. options.GetProperty("thresholds").EnumerateObject().Select(t => t.Name)];

    [Fact]
    public async Task Black_friday_sends_customers_at_a_rate_that_the_shop_can_not_slow_down()
    {
        var scenario = OnlyScenario(await k6.InspectAsync("black-friday"));

        scenario.GetProperty("executor").GetString().ShouldBe("constant-arrival-rate");
        scenario.GetProperty("rate").GetInt32().ShouldBe(100);
        scenario.GetProperty("timeUnit").GetString().ShouldBe("1s");
    }

    [Theory]
    [InlineData(100)]
    [InlineData(10)]
    public async Task There_are_enough_users_to_keep_up_the_rate(int rate)
    {
        var scenario = OnlyScenario(await k6.InspectAsync("black-friday", $"RATE={rate}"));

        // Little's law with 4.9 seconds per visit, and twice that much for a shop that has become slow.
        scenario.GetProperty("rate").GetInt32().ShouldBe(rate);
        scenario.GetProperty("preAllocatedVUs").GetInt32().ShouldBeGreaterThanOrEqualTo((int)(rate * 4.9 * 2));
    }

    [Fact]
    public async Task A_customer_who_was_never_sent_makes_the_test_red() =>
        Thresholds(await k6.InspectAsync("black-friday")).ShouldBe(["dropped_iterations", "http_req_failed", "http_req_duration{name:browse}", "http_req_duration{name:checkout}"], ignoreOrder: true);

    [Fact]
    public async Task The_breakpoint_test_adds_customers_until_a_promise_is_broken_and_stops_there()
    {
        var options = await k6.InspectAsync("breakpoint", "TO=300", "SECONDS=45");
        var scenario = OnlyScenario(options);

        scenario.GetProperty("executor").GetString().ShouldBe("ramping-arrival-rate");
        var stage = scenario.GetProperty("stages").EnumerateArray().Last();
        stage.GetProperty("target").GetInt32().ShouldBe(300);
        stage.GetProperty("duration").GetString().ShouldBe("45s");
        options.GetProperty("thresholds").GetProperty("dropped_iterations").EnumerateArray().ShouldAllBe(t => Stops(t));
    }

    [Theory]
    [InlineData("browse")]
    [InlineData("checkout")]
    public async Task Each_step_of_the_breakpoint_test_keeps_the_promise_by_itself(string name)
    {
        // Over the whole test, the many good answers of the beginning would hide the bad ones of the end.
        var steps = (await k6.InspectAsync("breakpoint", "TO=300")).GetProperty("thresholds").EnumerateObject().Where(t => t.Name.StartsWith($"http_req_duration{{name:{name},rate:")).ToList();

        steps.Select(t => t.Name.Split("rate:")[1].TrimEnd('}')).ShouldBe(Enumerable.Range(1, 10).Select(n => $"{n * 30}"), ignoreOrder: true);
        foreach (var step in steps) step.Value.EnumerateArray().ShouldAllBe(t => Stops(t), step.Name);
    }

    private static bool Stops(JsonElement threshold) => threshold.ValueKind == JsonValueKind.Object && threshold.GetProperty("abortOnFail").GetBoolean();

    [Fact]
    public async Task The_test_of_last_year_is_closed_and_stays_as_it_was() =>
        OnlyScenario(await k6.InspectAsync("last-year")).GetProperty("executor").GetString().ShouldBe("constant-vus");
}
