using System.Diagnostics;
using System.Net;
using Microsoft.Extensions.Logging;
using ShopFlow.Messaging;

namespace ShopFlow.Lab20.Tests;

public sealed class PaymentTests(Infrastructure all)
{
    private readonly string _trace = TestTrace.New(), _order = $"SF-{Guid.NewGuid():N}"[..11];

    private async Task<PaymentHost> OrderPlacedAsync(HttpStatusCode code, string answer)
    {
        var payment = await PaymentHost.StartAsync(all, code, answer);
        await payment.Neighbour.SayAsync(Topics.Orders, _order, new OrderPlaced(_order, "C-1042", "an@example.com", 25m, "card"), TestTrace.Parent(_trace));
        return payment;
    }

    [Fact]
    public async Task The_result_stays_in_the_trace_of_the_order()
    {
        await using var payment = await OrderPlacedAsync(HttpStatusCode.OK, """{"status":"succeeded"}""");
        var result = await payment.Neighbour.HearAsync(Topics.Payments, _order);
        result.ShouldNotBeNull();
        result.Value.Body.ShouldContain("Paid");
        result.Value.TraceParent.ShouldNotBeNull("the message has no traceparent").ShouldContain(_trace);
    }

    [Fact]
    public async Task An_answer_we_do_not_know_is_never_swallowed()
    {
        await using var payment = await OrderPlacedAsync(HttpStatusCode.OK, """{"status":"requires_review"}""");
        var result = await payment.Neighbour.HearAsync(Topics.Payments, _order, TimeSpan.FromSeconds(15));
        result.ShouldNotBeNull("nobody will ever tell the customer");
        result.Value.Body.ShouldContain("InReview");
        payment.Recorder.Lines.ShouldContain(l => l.Level == LogLevel.Warning && l.Text.Contains("requires_review") && Equals(l.Tags.GetValueOrDefault("order.id"), _order));
    }

    [Fact]
    public async Task Giving_up_makes_the_span_red()
    {
        await using var payment = await OrderPlacedAsync(HttpStatusCode.InternalServerError, """{"status":"error","message":"out of order"}""");
        var line = await Soon.Async(() => payment.Recorder.Lines.FirstOrDefault(l => l.Level == LogLevel.Error), l => l is not null, "the error in the log");
        line!.Trace.ShouldBe(_trace);
        var span = await Soon.Async(() => payment.Recorder.Trace(_trace).FirstOrDefault(s => s.DisplayName == "process orders.v1"), s => s is not null, "the span");
        span!.Status.ShouldBe(ActivityStatusCode.Error);
        payment.Recorder.Trace(_trace).Count(s => s.Kind == ActivityKind.Client).ShouldBe(3, "every attempt is a span of its own");
    }
}
