using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using ShopFlow.Ordering.Api;

namespace ShopFlow.Lab04.Tests;

public sealed class ContractTests(PostgresFixture postgres, ContractGate gate) : IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly OrderingApi _api = new(postgres);

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;
    public ValueTask DisposeAsync() => _api.DisposeAsync();

    /// <summary>Compiled into the app two years ago. Nobody can change it any more.</summary>
    private sealed record OldAppOrder(Guid Id, string Sku, int Quantity, decimal Total, string Status);

    [Fact]
    public async Task The_old_app_can_still_read_an_order()
    {
        var phone = new Phone(_api);

        using var response = await phone.OrderAsync(key: null, quantity: 2, version: "v1");

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var order = await response.Content.ReadFromJsonAsync<OldAppOrder>(Ct);   // threw JsonException the day "total" became an object
        order!.Total.ShouldBe(1_180_000m);
        order.Status.ShouldBe("placed");
    }

    [Fact]
    public async Task The_old_app_still_gets_errors_in_the_format_it_knows()
    {
        using var response = await new Phone(_api).OrderAsync(key: null, quantity: 200, version: "v1");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.JsonAsync()).GetProperty("error").GetString().ShouldBe("Quantity must be between 1 and 99");
    }

    [Fact]
    public async Task Both_versions_show_the_same_order()
    {
        var phone = new Phone(_api);
        using var created = await phone.OrderAsync(Guid.NewGuid().ToString(), quantity: 2);
        var id = await created.OrderIdAsync();

        var v1 = await (await phone.GetAsync($"/v1/orders/{id}")).JsonAsync();
        var v2 = await (await phone.GetAsync($"/v2/orders/{id}")).JsonAsync();

        v1.GetProperty("total").GetDecimal().ShouldBe(1_180_000m);
        v2.GetProperty("total").GetProperty("amount").GetDecimal().ShouldBe(1_180_000m);
        v2.GetProperty("total").GetProperty("currency").GetString().ShouldBe("VND");
    }

    [Theory, InlineData("v1"), InlineData("v2")]
    public async Task The_code_keeps_the_published_contract(string version)
    {
        var current = await _api.CreateClient().GetStringAsync($"/openapi/{version}.json", Ct);

        var (exitCode, report) = await gate.CompareAsync(ContractGate.Published(version), current, Ct);

        exitCode.ShouldBe(0, report);
    }

    [Theory]
    [InlineData("response field removed")]
    [InlineData("response field changed its type")]
    [InlineData("new enum value in a response")]
    [InlineData("new required header")]
    [InlineData("request rule became stricter")]
    [InlineData("endpoint removed")]
    public async Task The_gate_stops_a_breaking_change(string change)
    {
        var (exitCode, report) = await gate.CompareAsync(ContractGate.Published("v1"), Changed(change), Ct);

        report.ShouldContain("error");
        exitCode.ShouldBe(1, "the gate printed the problem, but a pipeline only looks at the exit code");
    }

    [Theory]
    [InlineData("new response field")]
    [InlineData("new optional query parameter")]
    [InlineData("new endpoint")]
    public async Task The_gate_lets_an_additive_change_through(string change)
    {
        var (exitCode, report) = await gate.CompareAsync(ContractGate.Published("v1"), Changed(change), Ct);

        report.ShouldContain("info");
        exitCode.ShouldBe(0, report);
    }

    [Fact]
    public async Task V1_announces_when_it_is_deprecated_and_when_it_stops()
    {
        using var response = await new Phone(_api).GetAsync("/v1/orders");

        response.Headers.GetValues("Deprecation").Single().ShouldBe("@1796083200");                       // RFC 9745: seconds, 2026-12-01 00:00 UTC
        response.Headers.GetValues("Sunset").Single().ShouldBe("Wed, 30 Jun 2027 00:00:00 GMT");          // RFC 8594: an HTTP date
        response.Headers.GetValues("Link").ShouldContain(link => link.Contains("rel=\"deprecation\"") && link.Contains("v1-to-v2"));
        response.Headers.GetValues("Link").ShouldContain(link => link.Contains("rel=\"sunset\""));
    }

    [Fact]
    public async Task V2_announces_nothing()
    {
        using var response = await new Phone(_api).GetAsync("/v2/orders");

        response.Headers.Contains("Deprecation").ShouldBeFalse();
        response.Headers.Contains("Sunset").ShouldBeFalse();
    }

    [Fact]
    public async Task The_metric_shows_who_still_uses_v1()
    {
        var versions = new List<object?>();
        var meters = _api.Services.GetService(typeof(IMeterFactory));
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Name == "shopflow.api.requests" && ReferenceEquals(instrument.Meter.Scope, meters)) l.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((_, _, tags, _) => { lock (versions) versions.Add(tags[0].Value); });
        listener.Start();
        var phone = new Phone(_api);

        await phone.GetAsync("/v1/orders");
        await phone.GetAsync("/v2/orders");

        versions.ShouldBe(["v1", "v2"]);
    }

    private static string Changed(string change)
    {
        var contract = JsonNode.Parse(ContractGate.Published("v1"))!;
        var post = contract["paths"]!["/v1/orders"]!["post"]!;
        var list = contract["paths"]!["/v1/orders"]!["get"]!;
        var order = contract["components"]!["schemas"]!["OrderV1"]!;
        switch (change)
        {
            case "response field removed":
                order["properties"]!.AsObject().Remove("total");
                order["required"]!.AsArray().RemoveAll(name => name!.GetValue<string>() == "total");
                break;
            case "response field changed its type": order["properties"]!["total"]!["type"] = "string"; break;
            case "new enum value in a response": contract["components"]!["schemas"]!["OrderStatus"]!["enum"]!.AsArray().Add("refunded"); break;
            case "new required header":
                post["parameters"]!.AsArray().Add(JsonNode.Parse("""{"name":"Idempotency-Key","in":"header","required":true,"schema":{"type":"string"}}"""));
                break;
            case "request rule became stricter": contract["components"]!["schemas"]!["PlaceOrder"]!["properties"]!["quantity"]!["maximum"] = 10; break;
            case "endpoint removed": contract["paths"]!.AsObject().Remove("/v1/orders/{id}"); break;
            case "new response field": order["properties"]!["note"] = JsonNode.Parse("""{"type":"string"}"""); break;
            case "new optional query parameter":
                list["parameters"]!.AsArray().Add(JsonNode.Parse("""{"name":"status","in":"query","schema":{"type":"string"}}"""));
                break;
            case "new endpoint": contract["paths"]!["/v1/orders/stats"] = JsonNode.Parse("""{"get":{"responses":{"200":{"description":"OK"}}}}"""); break;
            default: throw new ArgumentOutOfRangeException(nameof(change), change, null);
        }
        return contract.ToJsonString();
    }
}
