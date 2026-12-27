using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using ShopFlow.Tests;

namespace ShopFlow.AppHost.Tests;

/// <summary>
/// What a customer and the business see, on the real system. Few tests, because they are slow; they prove the WIRING
/// (connection strings, names, queues, health checks) that no other test can see. They run one after the other.
/// </summary>
[Trait("Category", "Integration")]
public sealed partial class WholeSystemTests(RunningSystem system) : IClassFixture<RunningSystem>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_order_is_paid_and_confirmed_and_the_customer_is_told()
    {
        var order = await PlacedAsync(await system.PlaceAsync(Ct, "CASE", 2));

        await StatusBecomesAsync(order, "Confirmed");

        // The page is put together from three services.
        var page = await system.OrderPageAsync(order, Ct);
        page.GetProperty("missing").GetArrayLength().ShouldBe(0, page.ToString());
        page.GetProperty("total").GetDecimal().ShouldBe(500_000m);
        var line = page.GetProperty("lines")[0];
        line.GetProperty("name").GetString().ShouldBe("Phone case");
        line.GetProperty("available").GetInt32().ShouldBe(await system.StockAsync("CASE", Ct));

        await NotificationsBecomeAsync(order, ["placed"]);
    }

    [Fact]
    public async Task A_declined_card_cancels_the_order_and_gives_the_stock_back()
    {
        var before = await system.StockAsync("PHONE", Ct);

        var order = await PlacedAsync(await system.PlaceAsync(Ct, "PHONE", 3));   // 60 million: over the limit of the card

        await StatusBecomesAsync(order, "Cancelled");
        await Eventually.HoldsAsync(async () => (await system.StockAsync("PHONE", Ct)).ShouldBe(before), Ct);
        await NotificationsBecomeAsync(order, ["cancelled", "placed"]);
    }

    [Fact]
    public async Task The_same_idempotency_key_gives_one_order_however_often_and_however_fast_it_comes()
    {
        var key = Guid.NewGuid().ToString();
        var before = await system.StockAsync("CHARGER", Ct);

        var atOnce = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => system.PlaceAsync(Ct, "CHARGER", 1, key)));
        var later = await system.PlaceAsync(Ct, "CHARGER", 1, key);

        var orders = await Task.WhenAll(atOnce.Append(later).Select(PlacedAsync));
        orders.Distinct().ShouldHaveSingleItem();
        later.Headers.GetValues("Idempotent-Replayed").ShouldBe(["true"]);
        (await system.StockAsync("CHARGER", Ct)).ShouldBe(before - 1);

        // The same key for something else is a bug of the client, not a repeated request.
        (await system.PlaceAsync(Ct, "CHARGER", 2, key)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await system.StockAsync("CHARGER", Ct)).ShouldBe(before - 1);
    }

    [Fact]
    public async Task While_Payment_is_down_orders_are_accepted_and_they_are_settled_when_it_returns()
    {
        await system.StopAsync("payment", Ct);
        Guid[] orders;
        try
        {
            orders = [await PlacedAsync(await system.PlaceAsync(Ct, "CASE", 1)), await PlacedAsync(await system.PlaceAsync(Ct, "CASE", 1))];
            // Notification has its own queue: it does not notice that Payment is away.
            foreach (var order in orders) await NotificationsBecomeAsync(order, ["placed"]);
            foreach (var order in orders) (await StatusAsync(order)).ShouldBe("Pending");
        }
        finally { await system.StartAsync("payment", Ct); }

        foreach (var order in orders) await StatusBecomesAsync(order, "Confirmed");
    }

    [Fact]
    public async Task While_Inventory_is_down_the_order_page_is_partial_and_a_repeated_order_succeeds_afterwards()
    {
        var order = await PlacedAsync(await system.PlaceAsync(Ct, "CASE", 1));
        var before = await system.StockAsync("CASE", Ct);
        var key = Guid.NewGuid().ToString();
        await system.StopAsync("inventory", Ct);
        try
        {
            var page = await system.OrderPageAsync(order, Ct);
            page.GetProperty("missing")[0].GetProperty("section").GetString().ShouldBe("stock");
            page.GetProperty("lines")[0].GetProperty("name").GetString().ShouldBe("Phone case");
            page.GetProperty("lines")[0].GetProperty("available").ValueKind.ShouldBe(JsonValueKind.Null);

            // New orders fail cleanly; Ordering is neither dead nor "not ready".
            (await system.PlaceAsync(Ct, "CASE", 1, key)).StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
            using var ordering = system.Client("ordering");
            (await ordering.GetAsync("/health/live", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
            (await ordering.GetAsync("/health/ready", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        }
        finally { await system.StartAsync("inventory", Ct); }

        // "Repeat the request with the same key" is what the 503 told the customer.
        await Eventually.HoldsAsync(async () => await PlacedAsync(await system.PlaceAsync(Ct, "CASE", 1, key)), Ct);
        (await system.StockAsync("CASE", Ct)).ShouldBe(before - 1);
    }

    [Fact]
    public async Task The_history_shows_a_new_order_and_later_its_new_status()
    {
        var order = await PlacedAsync(await system.PlaceAsync(Ct, "CASE", 2));

        // The page may answer "behind", but not more than a moment later the order is there, without a single call to Ordering.
        await Eventually.HoldsAsync(async () =>
        {
            var page = await system.HistoryPageAsync(Ct, placed: order);
            page.GetProperty("behind").GetBoolean().ShouldBeFalse();
            page.GetProperty("orders").EnumerateArray().Single(o => o.GetProperty("id").GetGuid() == order).GetProperty("lines")[0].GetProperty("name").GetString().ShouldBe("Phone case");
        }, Ct);
        await HistoryBecomesAsync(order, "Confirmed");
    }

    [Fact]
    public async Task While_OrderHistory_is_down_only_its_page_is_gone_and_afterwards_nothing_is_missing()
    {
        await system.StopAsync("order-history", Ct);
        Guid order;
        try
        {
            order = await PlacedAsync(await system.PlaceAsync(Ct, "CASE", 1));
            await StatusBecomesAsync(order, "Confirmed");
            (await system.Shop.GetAsync("/web/my/orders", Ct)).StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        }
        finally { await system.StartAsync("order-history", Ct); }

        await HistoryBecomesAsync(order, "Confirmed");
    }

    [Fact]
    public async Task While_Kafka_is_down_Ordering_even_starts_and_sells_and_the_history_catches_up()
    {
        Guid order;
        await using (await system.FreezeAsync("kafka", Ct))
        {
            await system.StopAsync("ordering", Ct);
            await system.StartAsync("ordering", Ct);
            // The connections to the old process are gone; a customer repeats with the same key.
            var key = Guid.NewGuid().ToString();
            order = Guid.Empty;
            await Eventually.HoldsAsync(async () => order = await PlacedAsync(await system.PlaceAsync(Ct, "CASE", 1, key)), Ct);
            await StatusBecomesAsync(order, "Confirmed");

            var page = await system.HistoryPageAsync(Ct, placed: order);
            page.GetProperty("behind").GetBoolean().ShouldBeTrue();
            page.GetProperty("orders").EnumerateArray().ShouldNotContain(o => o.GetProperty("id").GetGuid() == order);
        }

        await HistoryBecomesAsync(order, "Confirmed", seconds: 120);
    }

    [Fact]
    public async Task A_customer_pays_the_price_he_has_seen_or_is_asked_again()
    {
        using var catalog = system.Client("catalog", Caller.Staff("hoa", "prices.write"));
        (await system.Shop.GetFromJsonAsync<JsonElement>("/api/products/CHARGER", Ct)).GetProperty("price").GetDecimal().ShouldBe(690_000);
        (await catalog.PutAsJsonAsync("/products/CHARGER/price", new { price = 750_000 }, Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        try
        {
            var key = Guid.NewGuid().ToString();
            var refused = await system.PlaceAsync(Ct, "CHARGER", 1, key, expectedTotal: 690_000);
            refused.StatusCode.ShouldBe(HttpStatusCode.Conflict);
            (await refused.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("total").GetDecimal().ShouldBe(750_000);

            await PlacedAsync(await system.PlaceAsync(Ct, "CHARGER", 1, key, expectedTotal: 750_000));
        }
        finally { await catalog.PutAsJsonAsync("/products/CHARGER/price", new { price = 690_000 }, Ct); }
    }

    [Fact]
    public async Task One_noisy_client_gets_429_and_the_others_do_not_notice()
    {
        using var noisy = system.Client("gateway");   // no key: 20 requests per second

        var answers = await Task.WhenAll(Enumerable.Range(0, 100).Select(_ => noisy.GetAsync("/api/products", Ct)));

        answers.ShouldContain(a => a.StatusCode == HttpStatusCode.TooManyRequests && a.Headers.RetryAfter != null);
        (await system.Shop.GetAsync("/api/products", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task What_is_not_routed_cannot_be_reached_from_outside()
    {
        foreach (var path in (string[])["/api/payments", "/stock?skus=CASE", $"/api/reservations/{Guid.NewGuid()}", "/my/orders", "/api/my/orders", "/status"])
            (await system.Shop.GetAsync(path, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound, path);
    }

    /// <summary>The gateway forwards everything below /api/orders to Ordering, so the internal endpoint must not be there.</summary>
    [Fact]
    public async Task Nobody_outside_can_cancel_or_approve_an_order()
    {
        var order = await WaitingAsync();
        foreach (var path in (string[])[$"/internal/orders/{order}/cancellation", $"/api/internal/orders/{order}/cancellation",
            $"/api/orders/{order}/cancellation", $"/api/orders/internal/orders/{order}/cancellation", $"/api/orders/{order}/decision", $"/orders/{order}/decision"])
            (await system.Shop.PostAsJsonAsync(path, new { reason = "x", approved = true }, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound, path);

        await DecideAsync(order, approved: false);
        await StatusBecomesAsync(order, "Cancelled");
    }

    [Fact]
    public async Task Nobody_sees_the_order_of_somebody_else()
    {
        var order = await PlacedAsync(await system.PlaceAsync(Ct, "CASE", 1));   // Lan
        using var minh = system.Outside(Caller.Customer("minh"));
        using var stranger = system.Outside(null);

        foreach (var path in (string[])[$"/web/orders/{order}", $"/api/orders/{order}"])
        {
            (await system.Shop.GetAsync(path, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK, path);
            (await minh.GetAsync(path, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound, path);   // not "forbidden": that would say it exists
            (await stranger.GetAsync(path, Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized, path);
        }
        (await minh.GetFromJsonAsync<JsonElement>("/web/my/orders", Ct)).GetProperty("orders").GetArrayLength().ShouldBe(0);
        (await stranger.GetAsync("/api/products/CASE", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    /// <summary>Three people try, through the same door. The answer is stored with the id of the one who may.</summary>
    [Fact]
    public async Task Only_an_approver_decides_and_the_history_knows_who_it_was()
    {
        var order = await WaitingAsync();
        var path = $"/api/instalments/{order}/decision";
        using var hoa = system.Outside(Caller.Staff("hoa", "instalments.decide"));   // staff, but another job
        (await system.Shop.PostAsJsonAsync(path, new { approved = true }, Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);   // the token of the shop is not for Fulfilment
        (await hoa.PostAsJsonAsync(path, new { approved = true }, Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await StatusAsync(order)).ShouldBe("Pending");

        (await DecideAsync(order, approved: false)).StatusCode.ShouldBe(HttpStatusCode.OK);

        await StatusBecomesAsync(order, "Cancelled");
        using var approver = Approver();
        (await approver.GetFromJsonAsync<JsonElement>($"/api/instalments/{order}", Ct)).GetProperty("decidedBy").GetString()
            .ShouldBe("00000000-0000-4000-8000-000000000003");   // Nam, in system/keycloak/shopflow-realm.json
    }

    [Fact]
    public async Task While_Keycloak_is_down_known_customers_go_on_and_others_are_told_to_wait()
    {
        using var hoa = system.Outside(Caller.Customer("hoa"));   // signed in, but the BFF has never asked anything for this person
        await PlacedAsync(await system.PlaceAsync(Ct, "CASE", 1));
        (await hoa.GetAsync("/api/orders/" + Guid.NewGuid(), Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        await using (await system.FreezeAsync("keycloak", Ct))
        {
            var order = await PlacedAsync(await system.PlaceAsync(Ct, "CASE", 1));
            await StatusBecomesAsync(order, "Confirmed");
            (await hoa.GetAsync("/web/my/orders", Ct)).StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        }

        (await hoa.GetAsync("/web/my/orders", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task An_order_in_instalments_waits_for_a_yes_and_only_the_down_payment_is_charged_once()
    {
        var contract = new WireContract();
        await using var wire = await Eavesdropper.StartAsync(await system.BrokerAsync(Ct), contract, Ct);
        var order = await WaitingAsync();   // 250,000 in 12 months
        using var payment = Support("payment");
        (await payment.GetAsync($"/payments/{order}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await StatusAsync(order)).ShouldBe("Pending");

        (await DecideAsync(order, approved: true)).StatusCode.ShouldBe(HttpStatusCode.OK);

        await StatusBecomesAsync(order, "Confirmed");
        (await DecideAsync(order, approved: false)).StatusCode.ShouldBe(HttpStatusCode.Conflict);
        await NotificationsBecomeAsync(order, ["placed"]);

        // Whoever asks again gets the first answer, whatever he asks for.
        using var charging = system.Client("payment", Caller.Service("fulfilment", "payments.charge"));
        var again = await charging.PutAsJsonAsync($"/payments/{order}", new { amount = 250_000 }, Ct);
        (await again.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("amount").GetDecimal().ShouldBe(75_000);
        using var ordering = system.Client("ordering", Caller.Service("fulfilment", "orders.cancel"));
        (await ordering.PostAsJsonAsync($"/internal/orders/{order}/cancellation", new { reason = "too late" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.Conflict);

        var seen = new List<string>();
        while (await wire.NextAsync(Ct) is { } json)
        {
            (await contract.ProblemsAsync(json)).ShouldBeEmpty(json);
            var message = JsonNode.Parse(json)!;
            if ((string)message["data"]!["orderId"]! != order.ToString()) continue;
            seen.Add((string)message["type"]!);
            if (seen[^1].EndsWith("order-placed.v1")) ((int)message["data"]!["installmentMonths"]!).ShouldBe(12);
        }
        seen.ShouldBe(["com.shopflow.ordering.order-placed.v1", "com.shopflow.payment.payment-settled.v1"]);
    }

    [Fact]
    public async Task Refused_instalments_cancel_the_order_and_give_the_stock_back()
    {
        var before = await system.StockAsync("CHARGER", Ct);
        var order = await WaitingAsync("CHARGER");
        (await system.StockAsync("CHARGER", Ct)).ShouldBe(before - 1);

        (await DecideAsync(order, approved: false)).StatusCode.ShouldBe(HttpStatusCode.OK);

        await StatusBecomesAsync(order, "Cancelled");
        await Eventually.HoldsAsync(async () => (await system.StockAsync("CHARGER", Ct)).ShouldBe(before), Ct);
        await NotificationsBecomeAsync(order, ["cancelled", "placed"]);
        using var payment = Support("payment");
        (await payment.GetAsync($"/payments/{order}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        // Temporal may ask twice.
        using var ordering = system.Client("ordering", Caller.Service("fulfilment", "orders.cancel"));
        var again = await ordering.PostAsJsonAsync($"/internal/orders/{order}/cancellation", new { reason = "again" }, Ct);
        again.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await again.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("version").GetInt32().ShouldBe(2);
    }

    [Fact]
    public async Task An_order_waits_through_a_restart_of_Fulfilment()
    {
        var order = await WaitingAsync();
        await system.StopAsync("fulfilment", Ct);
        await system.StartAsync("fulfilment", Ct);

        await WaitsAsync(order);
        await DecideAsync(order, approved: true);

        await StatusBecomesAsync(order, "Confirmed");
    }

    [Fact]
    public async Task While_Temporal_is_down_everything_starts_and_sells_and_the_order_in_instalments_waits_in_the_queue()
    {
        await system.StopAsync("temporal", Ct);
        Guid order;
        try
        {
            foreach (var service in (string[])["fulfilment", "ordering"])
            {
                await system.StopAsync(service, Ct);
                await system.StartAsync(service, Ct);   // = started and ready
            }
            order = await SoonPlacedAsync("CASE", months: 12);
            await StatusBecomesAsync(await SoonPlacedAsync("CASE", months: null), "Confirmed");

            using var fulfilment = Approver();
            (await fulfilment.GetAsync($"/api/instalments/{order}", Ct)).StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
            using var probe = system.Client("fulfilment");
            (await probe.GetAsync("/health/ready", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
            await Task.Delay(TimeSpan.FromSeconds(10), Ct);   // the message goes back to the queue a few times
        }
        finally { await system.StartAsync("temporal", Ct); }

        await WaitsAsync(order);
        await DecideAsync(order, approved: true);
        await StatusBecomesAsync(order, "Confirmed");
    }

    [Fact]
    public async Task An_order_that_is_paid_at_once_is_unknown_to_Fulfilment()
    {
        var order = await PlacedAsync(await system.PlaceAsync(Ct, "CASE", 1));
        await StatusBecomesAsync(order, "Confirmed");
        await WaitsAsync(await PlacedAsync(await system.PlaceAsync(Ct, "CASE", 1, installmentMonths: 6)));   // placed later, so the first one was handled

        using var fulfilment = Approver();
        (await fulfilment.GetAsync($"/api/instalments/{order}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await system.PlaceAsync(Ct, "CASE", 1, installmentMonths: 37)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Every_event_on_the_wire_matches_the_contract_file()
    {
        var contract = new WireContract();
        var before = await system.StockAsync("PHONE", Ct);
        await using var wire = await Eavesdropper.StartAsync(await system.BrokerAsync(Ct), contract, Ct);

        var order = await PlacedAsync(await system.PlaceAsync(Ct, "PHONE", 3));   // declined, so that all three events appear

        var seen = new List<string>();
        await Eventually.HoldsAsync(async () =>
        {
            while (await wire.NextAsync(Ct) is { } json)
            {
                (await contract.ProblemsAsync(json)).ShouldBeEmpty(json);
                if (json.Contains(order.ToString())) seen.Add((string)JsonNode.Parse(json)!["type"]!);
            }
            seen.Order().ShouldBe(["com.shopflow.ordering.order-cancelled.v1", "com.shopflow.ordering.order-placed.v1", "com.shopflow.payment.payment-settled.v1"]);
        }, Ct);
        await Eventually.HoldsAsync(async () => (await system.StockAsync("PHONE", Ct)).ShouldBe(before), Ct);   // leave nothing moving for the next test
    }

    [Fact]
    public async Task Every_event_in_the_log_matches_the_contract_file()
    {
        var contract = new WireContract();
        var order = await PlacedAsync(await system.PlaceAsync(Ct, "CASE", 1));

        // From the first event on, like every new reader.
        using var log = new LogReader(system.KafkaAddress, contract.LogTopic);
        var versions = new List<(int, string)>();
        await Eventually.HoldsAsync(async () =>
        {
            while (log.Next() is { } entry)
            {
                (await contract.ProblemsAsync(entry.Json)).ShouldBeEmpty(entry.Json);
                var data = JsonNode.Parse(entry.Json)!["data"]!;
                entry.Key.ShouldBe((string)data["orderId"]!);
                if (entry.Key == order.ToString()) versions.Add(((int)data["version"]!, (string)data["status"]!));
            }
            versions.Distinct().Order().ShouldBe([(1, "Pending"), (2, "Confirmed")]);
        }, Ct);
    }

    private async Task<Guid> WaitingAsync(string sku = "CASE")
    {
        var order = await PlacedAsync(await system.PlaceAsync(Ct, sku, 1, installmentMonths: 12));
        await WaitsAsync(order);
        return order;
    }

    private async Task WaitsAsync(Guid order)
    {
        using var fulfilment = Approver();
        await Eventually.HoldsAsync(async () =>
        {
            var answer = await fulfilment.GetAsync($"/api/instalments/{order}", Ct);
            answer.StatusCode.ShouldBe(HttpStatusCode.OK);
            (await answer.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("stage").GetString().ShouldBe("WaitingForApproval");
        }, Ct);
    }

    private async Task<HttpResponseMessage> DecideAsync(Guid order, bool approved)
    {
        using var fulfilment = Approver();
        return await fulfilment.PostAsJsonAsync($"/api/instalments/{order}/decision", new { approved }, Ct);
    }

    /// <summary>Nam decides about instalments. From outside, through the gateway, with the program of the staff.</summary>
    private HttpClient Approver() => system.Outside(Caller.Staff("nam", "instalments.decide"));

    private HttpClient Support(string service) => system.Client(service, Caller.Staff("nam", "support.read"));

    /// <summary>After a restart of Ordering the old connections are gone; a customer repeats with the same key.</summary>
    private async Task<Guid> SoonPlacedAsync(string sku, int? months)
    {
        var (key, order) = (Guid.NewGuid().ToString(), Guid.Empty);
        await Eventually.HoldsAsync(async () => order = await PlacedAsync(await system.PlaceAsync(Ct, sku, 1, key, installmentMonths: months)), Ct);
        return order;
    }

    private static async Task<Guid> PlacedAsync(HttpResponseMessage response)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private async Task<string?> StatusAsync(Guid order) => (await system.OrderPageAsync(order, Ct)).GetProperty("status").GetString();

    private Task StatusBecomesAsync(Guid order, string status) =>
        Eventually.HoldsAsync(async () => (await StatusAsync(order)).ShouldBe(status), Ct);

    private async Task NotificationsBecomeAsync(Guid order, string[] kinds)
    {
        using var notification = Support("notification");
        await Eventually.HoldsAsync(async () =>
            (await notification.GetFromJsonAsync<JsonElement>($"/notifications/{order}", Ct)).EnumerateArray()
                .Select(n => n.GetProperty("kind").GetString()!).Order().ShouldBe(kinds), Ct);
    }

    private async Task HistoryBecomesAsync(Guid order, string status, int seconds = 60)
    {
        try
        {
            await Eventually.HoldsAsync(async () => (await system.HistoryPageAsync(Ct)).GetProperty("orders").EnumerateArray()
                .Where(o => o.GetProperty("id").GetGuid() == order).Select(o => o.GetProperty("status").GetString()).ShouldBe([status]), Ct, seconds);
        }
        catch (ShouldAssertException e)
        {
            // Late (lag), or never written to Kafka (no lag)? Without this line nobody can tell afterwards.
            using var history = Support("order-history");
            throw new ShouldAssertException($"{e.Message}\nOrder {order}, read model: {await history.GetStringAsync("/status", Ct)}", e);
        }
    }
}
