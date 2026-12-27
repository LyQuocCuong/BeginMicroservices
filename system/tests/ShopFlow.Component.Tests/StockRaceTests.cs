using System.Net;
using System.Net.Http.Json;
using ShopFlow.Inventory;
using ShopFlow.Tests;

namespace ShopFlow.Component.Tests;

/// <summary>
/// The everyday answer of Lab 14: one conditional UPDATE per product. No lock to forget, no Redis to keep in step.
/// </summary>
public sealed class StockRaceTests(Stores stores)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Two_hundred_orders_for_the_last_hundred_phones_sell_exactly_one_hundred()
    {
        using var inventory = ServiceHost.For<StockStore>(null, ("ConnectionStrings:database", await stores.NewDatabaseAsync(Ct))).SignIn("stock.read stock.reserve");
        // Not "ready": that would need RabbitMQ. The table is enough here.
        await Eventually.HoldsAsync(async () => (await inventory.Client.GetAsync("/stock?skus=PHONE", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK), Ct);

        // Every second order lists its products the other way round: the classic way to a deadlock.
        var answers = await Task.WhenAll(Enumerable.Range(0, 200).Select(i =>
        {
            StockLine[] lines = [new("PHONE", 1), new("CASE", 1)];
            return inventory.Client.PutAsJsonAsync($"/reservations/{Guid.NewGuid()}", new Reservation(i % 2 == 0 ? lines : [.. lines.Reverse()]), Ct);
        }));

        answers.Count(a => a.StatusCode == HttpStatusCode.NoContent).ShouldBe(100);
        answers.Count(a => a.StatusCode == HttpStatusCode.Conflict).ShouldBe(100);
        var stock = await inventory.Client.GetFromJsonAsync<StockLevel[]>("/stock?skus=PHONE,CASE", Ct);
        stock.ShouldBe([new("CASE", 900), new("PHONE", 0)]);   // an order that got no phone took no case either
    }
}
