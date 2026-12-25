using System.Net;
using System.Net.Http.Json;
using Npgsql;
using ShopFlow.Messaging;
using ShopFlow.Ordering;

namespace ShopFlow.Lab08.Tests;

public sealed class CheckoutTests(Containers containers) : ShopTest(containers)
{
    [Fact]
    public async Task The_customer_gets_an_answer_and_the_teams_do_their_part_afterwards()
    {
        await StartAsync("payment", "notification", "loyalty");
        var order = Request("SKU-001", 3);

        (await CheckoutAsync(order)).ShouldBe(HttpStatusCode.Created);

        (await StockAsync("SKU-001")).ShouldBe(999_997);   // reserved before the answer: the synchronous step
        await EventuallyAsync(async () => (await StatusOfAsync(order.OrderId)).ShouldBe(Order.Paid));
        await EventuallyAsync(async () => (await RowsAsync("notification", order.OrderId)).ShouldBe(1));
        await EventuallyAsync(async () => (await RowsAsync("loyalty", order.OrderId)).ShouldBe(1));
    }

    [Fact]
    public async Task Out_of_stock_is_known_immediately_and_nothing_is_published()
    {
        var order = Request("SKU-200");

        (await CheckoutAsync(order)).ShouldBe(HttpStatusCode.Conflict);

        (await StatusOfAsync(order.OrderId)).ShouldBeNull();
    }

    [Fact]
    public async Task Without_Inventory_there_is_no_checkout()
    {
        await StopAsync("inventory");
        (await CheckoutAsync(Request())).ShouldBe(HttpStatusCode.ServiceUnavailable);
    }

    [Fact]
    public async Task With_Loyalty_down_customers_still_order_and_Loyalty_catches_up()
    {
        await StartAsync("loyalty");
        await StopAsync("loyalty");          // its queue stays
        var orders = Enumerable.Range(0, 5).Select(_ => Request()).ToList();

        foreach (var order in orders) (await CheckoutAsync(order)).ShouldBe(HttpStatusCode.Created);

        await StartAsync("loyalty");
        foreach (var order in orders) await EventuallyAsync(async () => (await RowsAsync("loyalty", order.OrderId)).ShouldBe(1));
    }

    [Fact]
    public async Task With_the_broker_down_customers_still_order_and_the_event_leaves_later()
    {
        await StartAsync("loyalty");
        var order = Request();

        await Containers.PauseBrokerAsync();
        try { (await CheckoutAsync(order)).ShouldBe(HttpStatusCode.Created); }
        finally { await Containers.ResumeBrokerAsync(); }

        await EventuallyAsync(async () => (await RowsAsync("loyalty", order.OrderId)).ShouldBe(1));
    }

    [Fact]
    public async Task An_order_whose_process_died_before_sending_still_gets_its_event()
    {
        await StartAsync("loyalty");
        From<Outbox>("ordering").DieAfterCommit = true;
        var order = Request();
        (await CheckoutAsync(order)).ShouldBe(HttpStatusCode.Created);
        (await StoredEventsAsync()).ShouldBe(1);           // committed together with the order, not sent

        await StopAsync("ordering");
        await StartAsync("ordering");

        await EventuallyAsync(async () => (await RowsAsync("loyalty", order.OrderId)).ShouldBe(1));
    }

    [Fact]
    public async Task A_message_the_service_held_when_it_died_is_done_after_the_restart()
    {
        await StartAsync("loyalty");
        var order = Request();
        (await CheckoutAsync(order)).ShouldBe(HttpStatusCode.Created);
        await EventuallyAsync(async () => (await RowsAsync("loyalty", order.OrderId)).ShouldBe(1));
        // What a kill between "stored in the inbox" and "work committed" leaves behind.
        await EventuallyAsync(async () => (await From<NpgsqlDataSource>("loyalty").ExecuteAsync(
            "UPDATE wolverine.wolverine_incoming_envelopes SET status = 'Incoming', owner_id = 0, keep_until = NULL WHERE status = 'Handled'")).ShouldBe(1));
        await From<NpgsqlDataSource>("loyalty").ExecuteAsync("DELETE FROM journal");

        await StopAsync("loyalty");
        await StartAsync("loyalty");

        await EventuallyAsync(async () => (await RowsAsync("loyalty", order.OrderId)).ShouldBe(1));
    }

    [Fact]
    public async Task An_order_that_cannot_be_stored_leaves_no_event_and_no_reservation()
    {
        From<Outbox>("ordering").DieAfterCommit = true;    // whatever is stored stays visible
        await From<NpgsqlDataSource>("ordering").ExecuteAsync("ALTER TABLE orders ADD CHECK (total < 100)");
        var order = Request("SKU-001", 500);

        (await CheckoutAsync(order)).ShouldBe(HttpStatusCode.InternalServerError);

        (await StoredEventsAsync()).ShouldBe(0);
        (await StockAsync("SKU-001")).ShouldBe(1_000_000);
    }

    [Fact]
    public async Task The_same_checkout_sent_twice_is_one_order_and_one_event()
    {
        From<Outbox>("ordering").DieAfterCommit = true;
        var order = Request();

        (await CheckoutAsync(order)).ShouldBe(HttpStatusCode.Created);
        (await CheckoutAsync(order)).ShouldBe(HttpStatusCode.OK);

        (await StoredEventsAsync()).ShouldBe(1);
        (await StockAsync("SKU-001")).ShouldBe(999_999);
    }

    [Fact]
    public async Task A_declined_card_cancels_the_order_and_gives_the_stock_back()
    {
        await StartAsync("payment");
        var order = Request("SKU-001", 5_000);             // more than the card allows

        (await CheckoutAsync(order)).ShouldBe(HttpStatusCode.Created);

        await EventuallyAsync(async () => (await StatusOfAsync(order.OrderId)).ShouldBe(Order.Cancelled));
        await EventuallyAsync(async () => (await StockAsync("SKU-001")).ShouldBe(1_000_000));
    }

    [Fact]
    public async Task A_new_team_joins_while_Ordering_keeps_running()
    {
        var ordering = From<Checkout>("ordering");

        await StartAsync("analytics");                     // Ordering was built and started without knowing it
        var order = Request();
        (await CheckoutAsync(order)).ShouldBe(HttpStatusCode.Created);

        await EventuallyAsync(async () => (await RowsAsync("analytics", order.OrderId)).ShouldBe(1));
        From<Checkout>("ordering").ShouldBeSameAs(ordering);
    }

    private Task<int> StockAsync(string sku) => Http.GetFromJsonAsync<int>(Url("inventory", $"/stock/{sku}"), Ct);
    private Task<long> StoredEventsAsync() =>
        From<NpgsqlDataSource>("ordering").ScalarAsync<long>("SELECT count(*) FROM wolverine.wolverine_outgoing_envelopes");
}
