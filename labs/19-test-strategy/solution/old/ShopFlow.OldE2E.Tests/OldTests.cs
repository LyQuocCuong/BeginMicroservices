using System.Net.Http.Json;
using System.Text.Json;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

[assembly: AssemblyFixture(typeof(ShopFlow.OldE2E.Tests.Staging))]

namespace ShopFlow.OldE2E.Tests;

/// <summary>The one environment that everybody shares: one system, one database, one customer.</summary>
public sealed class Staging : IAsyncLifetime
{
    private DistributedApplication app = null!;
    public HttpClient Ordering { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        // STAGING_URL = an Ordering that already runs. Then a run costs no start, but it also finds the data of the last run.
        if (Environment.GetEnvironmentVariable("STAGING_URL") is { } url) { Ordering = new() { BaseAddress = new(url) }; return; }
        var host = await DistributedApplicationTestingBuilder.CreateAsync<Program>(["--PaymentWindow=00:00:05"]);
        host.Services.AddLogging(logging => logging.AddFilter("ShopFlow.AppHost.Resources", LogLevel.Warning).AddFilter("Microsoft.Extensions.Diagnostics.HealthChecks", LogLevel.None));
        app = await host.BuildAsync();
        await app.StartAsync();
        foreach (var service in new[] { "catalog", "ordering", "payment" }) await app.ResourceNotifications.WaitForResourceHealthyAsync(service);
        Ordering = app.CreateHttpClient("ordering", "http");
    }

    public async Task<JsonElement> PlaceAsync(string sku, int quantity) =>
        await (await Ordering.PostAsJsonAsync("/orders", new { customerId = "C-1042", sku, quantity })).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>();

    public async Task<JsonElement> ReadAsync(JsonElement order) => await Ordering.GetFromJsonAsync<JsonElement>($"/orders/{order.GetProperty("id").GetGuid()}");

    public ValueTask DisposeAsync() => app?.DisposeAsync() ?? ValueTask.CompletedTask;
}

public sealed class PaymentTests(Staging staging)
{
    [Theory, InlineData(1), InlineData(2), InlineData(3), InlineData(4)]
    public async Task Order_gets_paid(int quantity)
    {
        var order = await staging.PlaceAsync("TEA-01", quantity);
        await Task.Delay(1000);   // was 500 until it became too red
        (await staging.ReadAsync(order)).GetProperty("status").GetString().ShouldBe("Paid");
    }

    [Fact]
    public async Task Order_without_money_is_cancelled()
    {
        var order = await staging.PlaceAsync("POT-03", 3);   // the bank refuses more than 10 million
        await Task.Delay(1000);
        (await staging.ReadAsync(order)).GetProperty("status").GetString().ShouldBe("AwaitingPayment");
        await Task.Delay(6000);
        (await staging.ReadAsync(order)).GetProperty("status").GetString().ShouldBe("Cancelled");
    }
}

public sealed class PriceTests(Staging staging)
{
    [Theory]
    [InlineData(1, 185_000), InlineData(9, 1_665_000), InlineData(10, 1_757_500), InlineData(11, 1_933_250), InlineData(49, 8_611_750), InlineData(50, 8_325_000)]
    public async Task Price_with_discount(int quantity, int total)
    {
        var order = await staging.PlaceAsync("TEA-01", quantity);
        await Task.Delay(500);   // "so that the order is there"
        (await staging.ReadAsync(order)).GetProperty("total").GetDecimal().ShouldBe(total);
    }
}

public sealed class MyOrdersTests(Staging staging)
{
    [Theory, InlineData("TEA-01"), InlineData("CUP-07")]
    public async Task New_order_is_the_last_one_in_my_list(string sku)
    {
        var order = await staging.PlaceAsync(sku, 1);
        await Task.Delay(500);
        var mine = await staging.Ordering.GetFromJsonAsync<JsonElement>("/customers/C-1042/orders");
        mine[mine.GetArrayLength() - 1].GetProperty("id").GetGuid().ShouldBe(order.GetProperty("id").GetGuid());
    }
}
