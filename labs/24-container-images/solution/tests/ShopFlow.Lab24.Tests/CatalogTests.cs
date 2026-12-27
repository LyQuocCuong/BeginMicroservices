using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace ShopFlow.Lab24.Tests;

public sealed record Page(string Sku, string Name, decimal Price, string PriceText, string DealEndsText);
public sealed record AboutPage(string Os, string User, bool Jit, long StartedInMs, long MemoryMb);

/// <summary>The usual tests: fast, and they run in the JIT on your machine. They never see the image.</summary>
public sealed class CatalogTests
{
    private static WebApplicationFactory<Program> Shop(string promotion) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseSetting("Promotion", promotion));

    [Theory]
    [InlineData("YearEndSale", 26_991_000)]
    [InlineData("BigOrderBonus", 29_490_000)]
    [InlineData("None", 29_990_000)]
    public async Task Marketing_picks_the_promotion_by_name(string promotion, decimal price)
    {
        await using var shop = Shop(promotion);
        (await shop.CreateClient().GetFromJsonAsync<Page>("/products/PHONE-15", TestContext.Current.CancellationToken))!.Price.ShouldBe(price);
    }

    [Fact]
    public async Task A_misspelled_promotion_stops_the_start()
    {
        await using var shop = Shop("YearEndSail");
        Should.Throw<Exception>(() => shop.CreateClient()).ToString().ShouldContain("YearEndSail");
    }
}
