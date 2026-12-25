using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using ShopFlow.Shop;

namespace ShopFlow.Lab12.Tests;

/// <summary>TODO 2. The five services run in memory, without delay: what counts is the number of calls.</summary>
public sealed class ComposerTests : IDisposable
{
    private readonly WebApplicationFactory<Program> _app = new WebApplicationFactory<Program>()
        .WithWebHostBuilder(b => b.UseSetting("Shop:LatencyMs", "0").UseSetting("Shop:Orders", "2000"));
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    public void Dispose() => _app.Dispose();

    [Fact]
    public async Task One_call_after_the_other_needs_more_calls_with_every_order()
    {
        (await HistoryComposer.NaiveAsync(new ShopClient(_app.CreateClient()), "C-00001", 5, Ct)).Calls.ShouldBeGreaterThan(2 + 5 * 3 - 1);
        (await HistoryComposer.NaiveAsync(new ShopClient(_app.CreateClient()), "C-00001", 10, Ct)).Calls.ShouldBeGreaterThan(2 + 10 * 3 - 1);
    }

    [Fact]
    public async Task Batched_gives_the_same_page_with_one_call_per_service()
    {
        var naive = await HistoryComposer.NaiveAsync(new ShopClient(_app.CreateClient()), "C-00001", 10, Ct);
        var batched = await HistoryComposer.BatchedAsync(new ShopClient(_app.CreateClient()), "C-00001", 10, Ct);

        batched.Calls.ShouldBe(5);
        batched.Orders.Count.ShouldBe(10);
        JsonSerializer.Serialize(batched.Orders).ShouldBe(JsonSerializer.Serialize(naive.Orders));
    }

    [Fact]
    public async Task A_filter_over_two_services_reads_everything_to_show_a_little()
    {
        var grid = await HistoryComposer.GridAsync(new ShopClient(_app.CreateClient()), "card", "GHN", 5, Ct);

        grid.Orders.Count.ShouldBe(5);
        grid.Orders.ShouldAllBe(o => o.PaymentMethod == "card" && o.Carrier == "GHN");
        grid.Orders.Select(o => o.ShippedAt).ShouldBeInOrder(SortDirection.Descending);
        grid.Total.ShouldBeGreaterThan(100);
        grid.Rows.ShouldBeGreaterThan(grid.Total);
    }
}
