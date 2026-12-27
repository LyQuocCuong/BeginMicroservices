using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using ShopFlow.Messaging;

namespace ShopFlow.Lab20.Tests;

public sealed class OrderingTests(Infrastructure all) : IAsyncLifetime
{
    private readonly string _trace = TestTrace.New();
    private OrderingHost _ordering = null!;

    public async ValueTask InitializeAsync() => _ordering = await OrderingHost.StartAsync(all);
    public ValueTask DisposeAsync() => _ordering.DisposeAsync();

    [Fact]
    public async Task The_trace_survives_the_outbox()
    {
        var order = await _ordering.PlaceAsync(_trace);
        var message = await _ordering.Neighbour.HearAsync(Topics.Orders, order);
        message.ShouldNotBeNull();
        message.Value.TraceParent.ShouldNotBeNull("the message has no traceparent").ShouldContain(_trace);
    }

    [Fact]
    public async Task No_span_hangs_loose()
    {
        var order = await _ordering.PlaceAsync(_trace);
        var message = await _ordering.Neighbour.HearAsync(Topics.Orders, order);
        await _ordering.Neighbour.SayAsync(Topics.Payments, order, new PaymentFinished(order, "Paid"), message!.Value.TraceParent);
        var spans = await Soon.Async(() => _ordering.Recorder.Trace(_trace), s => s.Any(x => x.DisplayName == "process payments.v1"), "the span of the payment result");

        var known = spans.Select(s => s.SpanId.ToHexString()).Append("00000000000000aa").ToHashSet();
        spans.Where(s => !known.Contains(s.ParentSpanId.ToHexString())).Select(s => s.DisplayName).ShouldBeEmpty("their parent was never sent");
        _ordering.Inventory.TraceParent.ShouldNotBeNull().ShouldContain(_trace);
        known.ShouldContain(_ordering.Inventory.TraceParent!.Split('-')[2]);
    }

    [Fact]
    public async Task Every_span_that_says_what_happens_and_every_log_line_carries_the_order_id()
    {
        var order = await _ordering.PlaceAsync(_trace);
        await _ordering.Neighbour.SayAsync(Topics.Payments, order, new PaymentFinished(order, "Paid"), TestTrace.Parent(_trace));
        var lines = await Soon.Async(() => _ordering.Recorder.Lines.Where(l => l.Trace == _trace).ToList(), l => l.Any(x => x.Text == "Order is Paid"), "the last log line");

        lines.Select(l => l.Tags.GetValueOrDefault("order.id")).ShouldAllBe(id => Equals(id, order));
        var spans = await Soon.Async(() => _ordering.Recorder.Trace(_trace), s => s.Any(x => x.DisplayName == "process payments.v1"), "the span of the payment result");
        foreach (var name in new[] { "POST /orders", "process payments.v1" })
            spans.Single(s => s.DisplayName == name).GetTagItem("order.id").ShouldBe(order);
    }

    [Fact]
    public async Task The_email_address_is_not_in_the_logs()
    {
        await _ordering.PlaceAsync(_trace);
        var lines = await Soon.Async(() => _ordering.Recorder.Lines.Where(l => l.Trace == _trace).ToList(), l => l.Count > 0, "a log line");
        JsonSerializer.Serialize(lines).ShouldNotContain("an@example.com");
        lines.ShouldContain(l => l.Text.Contains("C-1042"));
    }

    [Fact]
    public async Task An_order_is_counted_when_it_is_placed_and_once_when_it_is_finished()
    {
        var order = await _ordering.PlaceAsync(_trace, "wallet");
        var placed = _ordering.Metric("shopflow.orders.placed").ShouldHaveSingleItem();
        placed.Value.ShouldBe(1);
        placed.Tags.ShouldBe(new Dictionary<string, object?> { ["payment_method"] = "wallet" });

        for (var twice = 0; twice < 2; twice++) await _ordering.Neighbour.SayAsync(Topics.Payments, order, new PaymentFinished(order, "InReview"), TestTrace.Parent(_trace));
        await Soon.Async(() => _ordering.Recorder.Trace(_trace), s => s.Count(x => x.DisplayName == "process payments.v1") == 2, "both messages");
        var finished = _ordering.Metric("shopflow.orders.finished").ShouldHaveSingleItem();
        finished.Value.ShouldBe(1);
        finished.Tags.ShouldBe(new Dictionary<string, object?> { ["result"] = "InReview" });
        (await _ordering.OrderAsync(order)).Status.ShouldBe("InReview");
    }

    [Fact]
    public async Task The_duration_leads_to_its_trace()
    {
        var order = await _ordering.PlaceAsync(_trace);
        await _ordering.Neighbour.SayAsync(Topics.Payments, order, new PaymentFinished(order, "Paid"), TestTrace.Parent(_trace));
        var duration = (await Soon.Async(() => _ordering.Metric("shopflow.order.duration"), p => p.Count > 0, "the duration")).ShouldHaveSingleItem();
        duration.Value.ShouldBe(1);
        duration.ExemplarTraces.ShouldBe([_trace]);
        duration.Buckets.ShouldBe([0.1, 0.25, 0.5, 1, 2.5, 5, 10, 30, 60, 300, double.PositiveInfinity]);
    }

    [Fact]
    public async Task Orders_that_wait_too_long_are_counted()
    {
        await _ordering.PlaceAsync(_trace);
        await Soon.Async(() => _ordering.Metric("shopflow.orders.waiting"), p => p.SingleOrDefault()?.Value == 1, "one waiting order");
    }

    [Fact]
    public async Task What_a_stranger_types_does_not_become_a_time_series()
    {
        var response = await _ordering.Http.PostAsJsonAsync("/orders", new PlaceOrder("C-1", "a@b.example", "TEA-01", 1, Guid.NewGuid().ToString()), TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        _ordering.Metric("shopflow.orders.placed").ShouldBeEmpty();
    }

    [Fact]
    public async Task Housekeeping_makes_no_traces()
    {
        await _ordering.PlaceAsync(_trace);
        await Task.Delay(500, TestContext.Current.CancellationToken);     // the relay has looked at its table a few times
        _ordering.Recorder.Spans.Where(s => s.Source.Name == "Npgsql" && s.ParentSpanId == default).ShouldBeEmpty();
    }
}
