using Grpc.Core;
using ShopFlow.Contracts.Inventory.V1;

namespace ShopFlow.Lab05.Tests;

public sealed class StreamingTests : ShopTest
{
    [Fact]
    public async Task A_watcher_first_gets_the_current_levels_and_then_only_changes()
    {
        Stock.Set("SKU-000001", 7);
        using var call = InventoryClient.WatchStock(new WatchStockRequest { Skus = { "SKU-000001", "SKU-000002" } }, cancellationToken: Ct);

        (await NextAsync(call)).ShouldBe(new StockLevel { Sku = "SKU-000001", OnHand = 7 });
        (await NextAsync(call)).Sku.ShouldBe("SKU-000002");

        Stock.Set("SKU-000999", 1);   // nobody asked for this one
        Stock.Set("SKU-000002", 3);
        (await NextAsync(call)).ShouldBe(new StockLevel { Sku = "SKU-000002", OnHand = 3 });
    }

    [Fact]
    public async Task When_the_client_leaves_the_server_forgets_the_watcher()
    {
        var call = InventoryClient.WatchStock(new WatchStockRequest { Skus = { "SKU-000001" } }, cancellationToken: Ct);
        await NextAsync(call);
        Stock.Watchers.ShouldBe(1);

        call.Dispose();   // the browser tab was closed

        await EventuallyAsync(() => Stock.Watchers, 0, "watchers");
        await EventuallyAsync(() => Inventory.Calls.Active, 0, "running calls");
    }

    [Fact]
    public async Task A_slow_reader_gets_the_latest_level_and_not_a_backlog()
    {
        using var watch = Stock.Watch(["SKU-000001"]);
        for (var i = 1; i <= 10_000; i++) Stock.Set("SKU-000001", i);

        (await watch.NextAsync(Ct)).ShouldBe("SKU-000001");
        Stock.OnHand("SKU-000001").ShouldBe(10_000);
        watch.NextAsync(new CancellationToken(canceled: true)).IsCompletedSuccessfully.ShouldBeFalse();   // nothing else is waiting
    }

    private static async Task<StockLevel> NextAsync(AsyncServerStreamingCall<StockLevel> call)
    {
        (await call.ResponseStream.MoveNext(Ct)).ShouldBeTrue("the stream ended");
        return call.ResponseStream.Current;
    }
}
