using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using ShopFlow.Lab18.Tests.Catalog;
using ShopFlow.Notification;
using ShopFlow.Ordering;

namespace ShopFlow.Lab18.Tests.Together;

/// <summary>What happened on production: the real Ordering calls the real Catalog.</summary>
public sealed class TicketTests
{
    [Fact]
    public async Task Both_services_together_work() =>
        await WithCatalog(null, async ordering =>
        {
            (await OrderAsync(ordering)).StatusCode.ShouldBe(HttpStatusCode.Created);
            var message = (await ordering.GetFromJsonAsync<JsonElement>("/outbox"))[0].GetRawText();
            OrderPlacedHandler.Handle(OrderPlacedHandler.Read(message)).Body.ShouldBe("Thank you. You pay 5,595,000 VND.");
        });

    [Fact]
    public async Task Without_unitsPerBox_no_order_can_be_placed() =>
        await WithCatalog("drop-unitsPerBox", async ordering => (await OrderAsync(ordering)).StatusCode.ShouldBe(HttpStatusCode.InternalServerError));

    private static Task<HttpResponseMessage> OrderAsync(HttpClient ordering) => ordering.PostAsJsonAsync("/orders", new PlaceOrder("lan", "TEA-01", 30));

    private static async Task WithCatalog(string? change, Func<HttpClient, Task> act)
    {
        using var catalog = new CatalogHost(change);
        using var ordering = new WebApplicationFactory<OrderingApp>().WithWebHostBuilder(b => b.UseSetting("Catalog:Url", catalog.Url.ToString()));
        await act(ordering.CreateClient());
    }
}
