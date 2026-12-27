using System.Diagnostics;
using ShopFlow.ServiceDefaults.Telemetry;

namespace ShopFlow.Platform.Tests;

/// <summary>The part of a trace that nobody does for us: Kafka (Lab 20).</summary>
public sealed class MessageTraceTests : IDisposable
{
    private readonly ActivityListener _everything = new() { ShouldListenTo = s => s.Name == ServiceTelemetry.SourceName, Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded };

    public MessageTraceTests() => ActivitySource.AddActivityListener(_everything);
    public void Dispose() => _everything.Dispose();

    [Fact]
    public void Sending_belongs_to_the_trace_of_whoever_sends()
    {
        using var handler = new Activity("handler").SetIdFormat(ActivityIdFormat.W3C).Start();
        using var sending = MessageTrace.StartSend("orders.v1");

        sending!.TraceId.ShouldBe(handler.TraceId);
        sending.ParentSpanId.ShouldBe(handler.SpanId);
    }

    [Fact]
    public void A_batch_is_a_trace_of_its_own_with_a_link_to_every_order()
    {
        using var before = new Activity("whatever this thread did last").SetIdFormat(ActivityIdFormat.W3C).Start();
        const string first = "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01", second = "00-1af7651916cd43dd8448eb211c80319c-b7ad6b7169203332-01";

        using var batch = MessageTrace.StartBatch("orders.v1", [first, null, "nonsense", second]);

        batch!.ParentId.ShouldBeNull();
        batch.TraceId.ShouldNotBe(before.TraceId);
        batch.Links.Select(l => l.Context.TraceId.ToHexString()).ShouldBe(["0af7651916cd43dd8448eb211c80319c", "1af7651916cd43dd8448eb211c80319c"]);
        batch.GetTagItem("messaging.batch.message_count").ShouldBe(4);
    }

    [Fact]
    public void Without_anybody_who_listens_nothing_breaks()
    {
        _everything.Dispose();
        using var other = MessageTrace.StartBatch("orders.v1", [null]);
        ServiceTelemetry.ThisIsAbout(Guid.NewGuid());
    }
}
