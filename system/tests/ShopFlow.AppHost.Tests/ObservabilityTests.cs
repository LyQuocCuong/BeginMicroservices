using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using RabbitMQ.Client;
using ShopFlow.Tests;

namespace ShopFlow.AppHost.Tests;

/// <summary>
/// Does what we built to see the system really see it? The rules and the code are tested elsewhere. Here is the question that only the whole
/// system can answer: do both sides use the same names?
/// </summary>
public sealed partial class WholeSystemTests
{
    [Fact]
    public async Task One_order_is_one_trace_through_all_services_and_the_history_links_to_it()
    {
        var order = await PlacedAsync(await system.PlaceAsync(Ct, "CASE", 1));
        await HistoryBecomesAsync(order, "Confirmed");

        // The collector waits 10 seconds until it believes that a trace is complete.
        using var tempo = system.Watcher("tempo");
        await Eventually.HoldsAsync(async () =>
        {
            var trace = (await SearchAsync($"{{ span.order.id = \"{order}\" }}")).ShouldHaveSingleItem();
            var services = (await tempo.GetFromJsonAsync<JsonElement>($"/api/traces/{trace}", Ct)).GetProperty("batches").EnumerateArray()
                .SelectMany(b => b.GetProperty("resource").GetProperty("attributes").EnumerateArray())
                .Where(a => a.GetProperty("key").GetString() == "service.name").Select(a => a.GetProperty("value").GetProperty("stringValue").GetString()!).Distinct();
            foreach (var service in (string[])["gateway", "ordering", "catalog", "inventory", "payment", "notification"]) services.ShouldContain(service);

            // The history takes orders in batches, and a batch has many parents. So it has links instead.
            (await SearchAsync($"{{ resource.service.name = \"order-history\" && link:traceID = \"{trace}\" }}")).ShouldNotBeEmpty();
        }, Ct);

        async Task<string[]> SearchAsync(string query)
        {
            var found = await tempo.GetFromJsonAsync<JsonElement>($"/api/search?q={Uri.EscapeDataString(query)}", Ct);
            return found.TryGetProperty("traces", out var traces) ? [.. traces.EnumerateArray().Select(t => t.GetProperty("traceID").GetString()!)] : [];
        }
    }

    /// <summary>
    /// A rule about a metric that does not exist is valid, passes every test with made-up numbers, and never fires. All it takes is a library
    /// that calls its metric a little differently.
    /// </summary>
    [Fact]
    public async Task Every_metric_in_the_rules_exists_with_the_labels_the_rules_use()
    {
        await StatusBecomesAsync(await PlacedAsync(await system.PlaceAsync(Ct, "CASE", 1)), "Confirmed");
        var rules = string.Concat(Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "rules")).Select(File.ReadAllText));
        var metrics = Regex.Matches(rules, @"\b(shopflow|dotnet|db_client|wolverine)_(?!connection_(pool_name|state)\b)\w+").Select(m => m.Value).Distinct().ToList();
        metrics.Count.ShouldBeGreaterThanOrEqualTo(6);
        metrics.Remove("wolverine_dead_letter_queue_Messages_total").ShouldBeTrue();   // born with the first dead letter: see below

        await Eventually.HoldsAsync(async () =>
        {
            foreach (var metric in metrics) (await QueryAsync(metric)).ShouldNotBeEmpty(metric);
            foreach (var slo in (string[])["checkout", "confirmation"]) (await QueryAsync($"slo:sli_bad:ratio_rate5m{{slo=\"{slo}\"}}")).ShouldNotBeEmpty(slo);
            (await QueryAsync("db_client_connection_max{service_name=\"ordering\",instance!=\"\",db_client_connection_pool_name=~\".*Application Name=(requests|messaging).*\"} == 25"))
                .Count.ShouldBe(2, "Ordering has two pools, and neither may take the whole server");
        }, Ct, seconds: 90);
    }

    /// <summary>The whole way: a message nobody can handle, a counter in Ordering, the collector, Prometheus, Alertmanager.</summary>
    [Fact]
    public async Task A_message_that_Ordering_gives_up_on_becomes_a_ticket()
    {
        await using (var connection = await new ConnectionFactory { Uri = await system.BrokerAsync(Ct) }.CreateConnectionAsync(Ct))
        await using (var channel = await connection.CreateChannelAsync(cancellationToken: Ct))
            await channel.BasicPublishAsync("shopflow.payments", "payment.settled", mandatory: true, new BasicProperties { ContentType = "application/json" }, JsonSerializer.SerializeToUtf8Bytes(new
            {
                specversion = "1.0", id = Guid.NewGuid(), source = "payment", type = "com.shopflow.payment.payment-settled.v1", time = DateTimeOffset.UtcNow,
                datacontenttype = "application/json", data = new { orderId = Guid.NewGuid(), approved = true, reason = (string?)null },   // for an order that does not exist
            }), Ct);

        using var alertmanager = system.Watcher("alertmanager");
        await Eventually.HoldsAsync(async () =>
        {
            var alerts = await alertmanager.GetFromJsonAsync<JsonElement>("/api/v2/alerts?filter=alertname%3D%22DeadLetters%22", Ct);
            var alert = alerts.EnumerateArray().ShouldHaveSingleItem();
            alert.GetProperty("labels").GetProperty("service_name").GetString().ShouldBe("ordering");
            alert.GetProperty("receivers")[0].GetProperty("name").GetString().ShouldBe("tickets");
        }, Ct, seconds: 90);
    }

    /// <summary>What watches the shop must never be the reason that the shop is closed.</summary>
    [Fact]
    public async Task While_the_collector_is_frozen_the_shop_sells_as_fast_as_before()
    {
        await using (await system.FreezeAsync("collector", Ct))
        {
            var started = DateTime.UtcNow;
            for (var i = 0; i < 20; i++) await PlacedAsync(await system.PlaceAsync(Ct, "CASE", 1));
            (DateTime.UtcNow - started).ShouldBeLessThan(TimeSpan.FromSeconds(10));
            await StatusBecomesAsync(await PlacedAsync(await system.PlaceAsync(Ct, "CASE", 1)), "Confirmed");
        }
    }

    private async Task<IReadOnlyList<JsonElement>> QueryAsync(string promql)
    {
        using var prometheus = system.Watcher("prometheus");
        var answer = await prometheus.GetAsync($"/api/v1/query?query={Uri.EscapeDataString(promql)}", Ct);
        answer.StatusCode.ShouldBe(HttpStatusCode.OK, promql);
        return [.. (await answer.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("data").GetProperty("result").EnumerateArray()];
    }
}
