using System.Diagnostics;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Trace;

namespace ShopFlow.Lab20.Tests;

/// <summary>
/// The real Collector with our real configuration. Only the last step is different: it prints what it would have passed on.
/// "otelcol validate" says whether the file can be read. It does not say whether it does what we want.
/// </summary>
public sealed class CollectorFixture : IAsyncLifetime
{
    private const string PrintInstead = """
        exporters: { debug: { verbosity: detailed } }
        service: { pipelines: { traces: { exporters: [debug] }, logs: { exporters: [debug] }, metrics: { exporters: [debug] } } }
        """;

    private readonly IContainer _collector = new ContainerBuilder("otel/opentelemetry-collector-contrib:0.167.0")
        .WithResourceMapping(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "observability", "collector.yaml")), FilePath.Of("/etc/lab/collector.yaml"))
        .WithResourceMapping(System.Text.Encoding.UTF8.GetBytes(PrintInstead), FilePath.Of("/etc/lab/print.yaml"))
        .WithCommand("--config=/etc/lab/collector.yaml", "--config=/etc/lab/print.yaml")
        .WithEnvironment("SAMPLE_PERCENT", "0").WithEnvironment("DECISION_WAIT", "1s")
        .WithPortBinding(4317, true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("Everything is ready"))
        .Build();

    private readonly ActivitySource _source = new($"collector-test-{Guid.NewGuid():N}");
    private TracerProvider _traces = null!;
    public ILoggerFactory Logs { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        await _collector.StartAsync();
        var endpoint = new Uri($"http://{_collector.Hostname}:{_collector.GetMappedPublicPort(4317)}");
        _traces = Sdk.CreateTracerProviderBuilder().AddSource(_source.Name).AddOtlpExporter(o => o.Endpoint = endpoint).Build();
        Logs = LoggerFactory.Create(l => l.AddOpenTelemetry(o => { o.IncludeFormattedMessage = true; o.AddOtlpExporter(e => e.Endpoint = endpoint); }));
    }

    public string Span(string name, TimeSpan duration, Action<Activity>? change = null)
    {
        var start = DateTimeOffset.UtcNow - duration;
        using var span = _source.StartActivity(name, ActivityKind.Internal, default(ActivityContext), startTime: start)!;
        change?.Invoke(span);
        span.SetEndTime(start.UtcDateTime + duration);
        return span.TraceId.ToHexString();
    }

    /// <summary>Everything that came out of the Collector, once <paramref name="expected"/> is there.</summary>
    public async Task<string> OutputAsync(string expected)
    {
        _traces.ForceFlush();
        for (var tries = 0; ; tries++)
        {
            var (stdout, stderr) = await _collector.GetLogsAsync();
            var output = stdout + stderr;
            if (output.Contains(expected)) return output;
            if (tries == 60) throw new TimeoutException($"The Collector never passed on: {expected}\n{output[^Math.Min(3000, output.Length)..]}");
            await Task.Delay(500);
        }
    }

    public async ValueTask DisposeAsync() { _traces.Dispose(); Logs.Dispose(); await _collector.DisposeAsync(); }
}

public sealed class CollectorTests(CollectorFixture collector) : IClassFixture<CollectorFixture>
{
    [Fact]
    public async Task Of_the_healthy_traces_only_the_chosen_part_is_kept_but_errors_and_slow_ones_always()
    {
        var healthy = collector.Span("healthy", TimeSpan.FromMilliseconds(50));
        var failed = collector.Span("failed", TimeSpan.FromMilliseconds(50), s => s.SetStatus(ActivityStatusCode.Error));
        var slow = collector.Span("slow", TimeSpan.FromSeconds(4));
        await collector.OutputAsync(failed);
        (await collector.OutputAsync(slow)).ShouldNotContain(healthy);
    }

    [Fact]
    public async Task Email_addresses_in_spans_are_masked_wherever_they_hide()
    {
        var trace = collector.Span("with-mail", TimeSpan.FromMilliseconds(50), s =>
        {
            s.SetTag("note", "attribute mai.tran@example.com");
            s.SetStatus(ActivityStatusCode.Error, "status mai.tran@example.com");
        });
        var second = collector.Span("with-event", TimeSpan.FromMilliseconds(50), s =>
        {
            s.AddEvent(new ActivityEvent("oops", tags: new() { ["exception.message"] = "event mai.tran@example.com" }));
            s.SetStatus(ActivityStatusCode.Error);
        });
        await collector.OutputAsync(trace);
        var output = await collector.OutputAsync(second);
        output.ShouldContain("attribute ***@***");
        output.ShouldContain("status ***@***");
        output.ShouldContain("event ***@***");
        output.ShouldNotContain("mai.tran@");
    }

    [Fact]
    public async Task Email_addresses_in_logs_are_masked_in_the_text_and_in_the_exception()
    {
        collector.Logs.CreateLogger("test").LogError(new InvalidOperationException("exception hoa.le@example.com"), "text {Mail}", "hoa.le@example.com");
        var output = await collector.OutputAsync("text ***@***");
        output.ShouldContain("exception ***@***");
        output.ShouldNotContain("hoa.le@");
    }
}
