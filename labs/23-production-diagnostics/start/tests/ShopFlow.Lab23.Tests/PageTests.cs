using System.Net;
using Microsoft.Extensions.DependencyInjection;
using ShopFlow.Shop;

namespace ShopFlow.Lab23.Tests;

/// <summary>What the customer sees. All of this works in every release, and has to work after your repair too.</summary>
public sealed class PageTests(ShopFixture shop) : IClassFixture<ShopFixture>
{
    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("healthy", "<h1>Tea number 7</h1>")]
    [InlineData("amber", "<p>Now: 12")]
    [InlineData("blue", "<p>4 stars</p>")]
    [InlineData("coral", "<li>Hanoi: 7</li>")]
    [InlineData("dune", "<ol>")]
    public async Task Every_release_shows_its_page(string release, string expected)
    {
        await using var app = shop.Start(release, new Reviews(Task.CompletedTask));

        (await app.CreateClient().GetStringAsync("/products/7", Stop)).ShouldContain(expected);
    }

    [Fact]
    public async Task A_product_that_does_not_exist_is_a_404()
    {
        await using var app = shop.Start("coral");

        (await app.CreateClient().GetAsync("/products/4711", Stop)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Coral_says_when_a_product_is_not_sold_any_more()
    {
        await using var app = shop.Start("coral");

        (await app.CreateClient().GetStringAsync("/products/100", Stop)).ShouldContain("Not sold any more");
    }

    [Fact]
    public async Task Dune_shows_the_last_twenty_changes_of_this_product_the_newest_first()
    {
        await using var app = shop.Start("dune");
        var client = app.CreateClient();
        var feed = app.Services.GetRequiredService<PriceFeed>();
        var noon = new DateTime(2026, 12, 27, 12, 0, 0, DateTimeKind.Utc);
        for (var i = 0; i < 25; i++)
        {
            feed.Publish(new(7, 100 + i, noon.AddSeconds(i)));
            feed.Publish(new(8, 999, noon.AddSeconds(i)));
        }

        var page = await client.GetStringAsync("/products/7", Stop);

        page.Split("<li>").Skip(1).Select(li => li.Split(' ')[1].Split('<')[0]).ShouldBe(Enumerable.Range(0, 20).Select(i => $"{124 - i}"));
    }
}
