using System.Diagnostics;
using System.Text;
using Confluent.Kafka;
using OpenTelemetry;
using OpenTelemetry.Trace;
using ShopFlow.Telemetry;

namespace ShopFlow.Lab20.Tests;

public sealed class MessageTraceTests : IDisposable
{
    private readonly TracerProvider _listening = Sdk.CreateTracerProviderBuilder().AddSource(Telemetry.Telemetry.SourceName, "test").Build();
    private readonly ActivitySource _test = new("test");

    [Fact]
    public void The_receiver_continues_the_trace_of_the_sender()
    {
        var headers = new Headers();
        string trace, span;
        using (var sending = MessageTrace.StartSend("orders.v1", TestTrace.Parent(TestTrace.New())))
        {
            MessageTrace.Inject(sending, headers);
            (trace, span) = (sending!.TraceId.ToHexString(), sending.SpanId.ToHexString());
        }

        using var processing = MessageTrace.StartProcess("orders.v1", headers);
        processing!.TraceId.ToHexString().ShouldBe(trace);
        processing.ParentSpanId.ToHexString().ShouldBe(span);
        processing.Kind.ShouldBe(ActivityKind.Consumer);
    }

    [Fact]
    public void A_message_belongs_to_the_trace_it_was_written_in_and_not_to_the_one_of_the_relay()
    {
        var wanted = TestTrace.New();
        using var relay = _test.StartActivity("relay loop");
        using var sending = MessageTrace.StartSend("orders.v1", TestTrace.Parent(wanted));
        sending!.TraceId.ToHexString().ShouldBe(wanted);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("nonsense")]
    public void Without_a_usable_header_a_new_trace_starts(string? value)
    {
        using var ambient = _test.StartActivity("whatever this thread did last");
        var headers = new Headers();
        if (value is not null) headers.Add(MessageTrace.Header, Encoding.ASCII.GetBytes(value));

        using var processing = MessageTrace.StartProcess("orders.v1", headers);
        processing.ShouldNotBeNull();
        processing.TraceId.ShouldNotBe(ambient!.TraceId);
        processing.ParentSpanId.ShouldBe(default);
    }

    [Fact]
    public void The_spans_use_the_names_of_the_semantic_conventions()
    {
        using var sending = MessageTrace.StartSend("orders.v1", null);
        sending!.DisplayName.ShouldBe("send orders.v1");
        sending.GetTagItem("messaging.system").ShouldBe("kafka");
        sending.GetTagItem("messaging.destination.name").ShouldBe("orders.v1");
        sending.GetTagItem("messaging.operation.type").ShouldBe("send");
    }

    public void Dispose() { _listening.Dispose(); _test.Dispose(); }
}
