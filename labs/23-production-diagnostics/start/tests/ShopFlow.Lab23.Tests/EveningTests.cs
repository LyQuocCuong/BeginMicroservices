using Microsoft.Extensions.DependencyInjection;
using ShopFlow.Shop;

namespace ShopFlow.Lab23.Tests;

/// <summary>
/// SPOILERS. Each test repeats in a second what an evening does to a release, so its body tells you the cause.
/// Write down your own diagnosis first, then read.
/// </summary>
public sealed class EveningTests(ShopFixture shop) : IClassFixture<ShopFixture>
{
    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Amber_survives_the_evening()
    {
        await using var app = shop.Start("amber");
        var client = app.CreateClient();
        await VisitAsync(200);
        var before = GC.GetTotalMemory(forceFullCollection: true);

        await VisitAsync(1000);

        (GC.GetTotalMemory(forceFullCollection: true) - before).ShouldBeLessThan(5_000_000, "bytes still in use after 1000 pages");

        async Task VisitAsync(int pages) { for (var i = 0; i < pages; i++) await client.GetStringAsync("/products/7", Stop); }
    }

    [Fact]
    public async Task Blue_survives_the_evening()
    {
        var answer = new TaskCompletionSource();
        await using var app = shop.Start("blue", new Reviews(answer.Task));
        await using var scope = app.Services.CreateAsyncScope();
        var extra = scope.ServiceProvider.GetRequiredService<IPageExtra>();

        // A thread of our own, so that the test does not suffer from what it is looking for.
        Task<string>? page = null;
        var thread = new Thread(() => { try { page = extra.RenderAsync(new(7, "Tea", 12), Stop); } catch (AggregateException) { } }) { IsBackground = true };
        thread.Start();
        var free = thread.Join(TimeSpan.FromSeconds(2));
        answer.SetResult();
        thread.Join();

        free.ShouldBeTrue("the thread is still busy, although the other service has not answered yet");
        (await page!).ShouldContain("4 stars");
    }

    [Fact]
    public async Task Coral_survives_the_evening()
    {
        await using var app = shop.Start("coral");
        var client = app.CreateClient();

        for (var i = 1; i <= 25; i++) (await client.GetAsync("/products/100", Stop)).IsSuccessStatusCode.ShouldBeTrue($"page {i}");

        (await client.GetStringAsync("/products/7", Stop)).ShouldContain("Hanoi: 7");
    }

    [Fact]
    public async Task Dune_survives_the_evening()
    {
        await using var app = shop.Start("dune");
        await app.CreateClient().GetStringAsync("/products/7", Stop);
        var feed = app.Services.GetRequiredService<PriceFeed>();
        var history = app.Services.GetRequiredService<Shop.Releases.PriceHistory>();
        var before = GC.GetTotalMemory(forceFullCollection: true);

        for (var i = 0; i < 300_000; i++) feed.Publish(new(1 + i % 1000, 9, DateTime.UtcNow));

        (GC.GetTotalMemory(forceFullCollection: true) - before).ShouldBeLessThan(5_000_000, "bytes still in use after 300,000 price changes");
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        history.Last(7, 20).Count.ShouldBe(20);
        (GC.GetAllocatedBytesForCurrentThread() - allocated).ShouldBeLessThan(20_000, "bytes allocated for one page");
    }
}
