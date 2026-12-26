using ShopFlow.FlashSale;
using ShopFlow.FlashSale.Desks;

namespace ShopFlow.Lab14.Tests;

public sealed class T4_LuaTests(Infrastructure infrastructure) : SaleTest(infrastructure)
{
    [Fact]
    public async Task Two_thousand_customers_and_ten_phones()
    {
        Replica[] shops = [await ReplicaAsync(DeskKind.RedisLua), await ReplicaAsync(DeskKind.RedisLua)];
        var outcomes = await RushAsync(10, Enumerable.Range(1, 2000).Select(i => (long)i), shops);

        outcomes.Count(o => o == BuyOutcome.Reserved).ShouldBe(10);
        outcomes.Count(o => o == BuyOutcome.SoldOut).ShouldBe(1990);
        ((int)await shops[0].Redis.StringGetAsync(shops[0].Keys.Stock)).ShouldBe(0);
    }

    [Fact]
    public async Task One_phone_per_customer_even_when_the_rest_is_sold_out()
    {
        var shop = await ReplicaAsync(DeskKind.RedisLua);
        await shop.OpenAsync(1);

        (await shop.BuyAsync(1)).ShouldBe(BuyOutcome.Reserved);
        (await shop.BuyAsync(2)).ShouldBe(BuyOutcome.SoldOut);
        // The answer got lost and the browser asks again: this customer HAS a phone.
        (await shop.BuyAsync(1)).ShouldBe(BuyOutcome.AlreadyBought);
    }

    [Fact]
    public async Task Every_yes_is_in_the_stream_at_the_same_moment()
    {
        var shop = await ReplicaAsync(DeskKind.RedisLua);
        await shop.OpenAsync(5);
        await shop.BuyAsync(11);
        await shop.BuyAsync(12);

        var orders = await shop.Redis.StreamRangeAsync(shop.Keys.Orders);
        orders.Select(o => (long)o["customer"]).ShouldBe([11L, 12L]);
    }

    [Fact]
    public async Task Without_a_stock_nothing_is_sold()
    {
        var shop = await ReplicaAsync(DeskKind.RedisLua);
        await shop.OpenAsync(5);
        await shop.Redis.KeyDeleteAsync(shop.Keys.Stock);       // Redis came back empty
        (await shop.BuyAsync(1)).ShouldBe(BuyOutcome.Closed);

        await shop.OpenAsync(5);
        await shop.Redis.StringSetAsync(shop.Keys.Closed, 1);   // closed for a check
        (await shop.BuyAsync(1)).ShouldBe(BuyOutcome.Closed);
    }
}
