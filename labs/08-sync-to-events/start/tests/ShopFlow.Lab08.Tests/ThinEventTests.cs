using System.Net;
using Npgsql;
using RabbitMQ.Client;
using ShopFlow.Messaging;
using ShopFlow.Ordering;
using ShopFlow.Services;

namespace ShopFlow.Lab08.Tests;

/// <summary>Break &amp; Fix: what an event with only an orderId does to the service that publishes it.</summary>
public sealed class ThinEventTests(Containers containers) : ShopTest(containers)
{
    private static readonly string[] Everyone = [.. Subscriber.All.Select(s => s.Role)];

    protected override string[] Services => ["catalog", "inventory"];

    [Fact]
    public async Task A_thin_event_comes_back_as_one_call_per_subscriber()
    {
        await StartWithAsync(["--Lab:ThinEvents=true"], ["ordering", .. Everyone]);
        await PlaceAndWaitAsync(orders: 4);
        From<Reads>("ordering").Count.ShouldBe(4 * Everyone.Length);
    }

    [Fact]
    public async Task A_fat_event_needs_no_call_back()
    {
        await StartAsync(["ordering", .. Everyone]);
        await PlaceAndWaitAsync(orders: 4);
        From<Reads>("ordering").Count.ShouldBe(0);
    }

    [Fact]
    public async Task A_thin_event_ends_in_the_dead_letter_queue_while_Ordering_is_down()
    {
        await StartWithAsync(["--Lab:ThinEvents=true"], "ordering", "loyalty");
        await StopAsync("loyalty");
        var order = Request();
        (await CheckoutAsync(order)).ShouldBe(HttpStatusCode.Created);
        await EventsSentAsync();
        await StopAsync("ordering");

        await StartAsync("loyalty");

        await using var broker = await BrokerAsync();
        await EventuallyAsync(async () => (await broker.MessageCountAsync("wolverine-dead-letter-queue", Ct)).ShouldBe(1u));
        (await RowsAsync("loyalty", order.OrderId)).ShouldBe(0);
    }

    [Fact]
    public async Task A_fat_event_is_handled_while_Ordering_is_down()
    {
        await StartAsync("ordering", "loyalty");
        await StopAsync("loyalty");
        var order = Request();
        (await CheckoutAsync(order)).ShouldBe(HttpStatusCode.Created);
        await EventsSentAsync();
        await StopAsync("ordering");

        await StartAsync("loyalty");

        await EventuallyAsync(async () => (await RowsAsync("loyalty", order.OrderId)).ShouldBe(1));
    }

    private Task EventsSentAsync() => EventuallyAsync(async () => (await From<NpgsqlDataSource>("ordering").ScalarAsync<long>(
        "SELECT count(*) FROM wolverine.wolverine_outgoing_envelopes")).ShouldBe(0));

    private async Task PlaceAndWaitAsync(int orders)
    {
        var requests = Enumerable.Range(0, orders).Select(_ => Request()).ToList();
        foreach (var request in requests) (await CheckoutAsync(request)).ShouldBe(HttpStatusCode.Created);
        foreach (var request in requests)
            foreach (var service in Everyone)
                await EventuallyAsync(async () => (await RowsAsync(service, request.OrderId)).ShouldBe(1));
    }
}
