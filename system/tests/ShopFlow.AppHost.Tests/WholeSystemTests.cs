using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace ShopFlow.AppHost.Tests;

/// <summary>
/// What a customer and the business see, on the real system. Few tests, because they are slow; they prove the WIRING
/// (connection strings, names, queues, health checks) that no other test can see. They run one after the other.
/// </summary>
[Trait("Category", "Integration")]
public sealed class WholeSystemTests(RunningSystem system) : IClassFixture<RunningSystem>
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
        foreach (var path in (string[])["/api/payments", "/stock?skus=CASE", $"/api/reservations/{Guid.NewGuid()}"])
            (await system.Shop.GetAsync(path, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound, path);
    }

    [Fact]
    public async Task Every_event_on_the_wire_matches_the_contract_file()
    {
        var contract = new WireContract();
        await using var wire = await Eavesdropper.StartAsync(await system.BrokerAsync(Ct), contract, Ct);

        var order = await PlacedAsync(await system.PlaceAsync(Ct, "PHONE", 3));   // declined, so that all three events appear

        var seen = new List<string>();
        await Eventually.HoldsAsync(async () =>
        {
            while (await wire.NextAsync(Ct) is { } json)
            {
                (await contract.ProblemsAsync(json)).ShouldBeEmpty(json);
                if (json.Contains(order.ToString())) seen.Add((string)System.Text.Json.Nodes.JsonNode.Parse(json)!["type"]!);
            }
            seen.Order().ShouldBe(["com.shopflow.ordering.order-cancelled.v1", "com.shopflow.ordering.order-placed.v1", "com.shopflow.payment.payment-settled.v1"]);
        }, Ct);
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
        using var notification = system.Client("notification");
        await Eventually.HoldsAsync(async () =>
            (await notification.GetFromJsonAsync<JsonElement>($"/notifications/{order}", Ct)).EnumerateArray()
                .Select(n => n.GetProperty("kind").GetString()!).Order().ShouldBe(kinds), Ct);
    }
}
