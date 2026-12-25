using Grpc.Core;
using ShopFlow.Catalog;
using ShopFlow.Contracts.Catalog.V1;

namespace ShopFlow.Lab05.Tests;

public sealed class DeadlineTests : ShopTest
{
    private static readonly GetOffersRequest Request = new() { Skus = { "SKU-000001", "SKU-000002" } };

    [Fact]
    public async Task Offers_combine_price_and_stock_of_two_services()
    {
        var response = await CatalogClient.GetOffersAsync(Request, cancellationToken: Ct);

        response.Offers.Count.ShouldBe(2);
        response.Offers[0].OnHand.ShouldBe(Stock.OnHand("SKU-000001"));
        response.Offers[0].Price.PriceCents.ShouldBe(Prices.Find("SKU-000001")!.Cents);
    }

    [Fact]
    public async Task The_deadline_of_the_cart_also_ends_the_call_to_inventory()
    {
        Fault.Hang();

        var call = CatalogClient.GetOffersAsync(Request, deadline: DateTime.UtcNow.AddSeconds(1), cancellationToken: Ct);
        await EventuallyAsync(() => Inventory.Calls.Active, 1, "Inventory is working on it");

        (await Should.ThrowAsync<RpcException>(call.ResponseAsync)).StatusCode.ShouldBe(StatusCode.DeadlineExceeded);
        await EventuallyAsync(() => Catalog.Calls.Active, 0, "running calls in Catalog");
        await EventuallyAsync(() => Inventory.Calls.Active, 0, "running calls in Inventory");
    }

    [Fact]
    public async Task Cancelling_at_the_cart_also_ends_the_call_to_inventory()
    {
        Fault.Hang();
        using var customer = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        var call = CatalogClient.GetOffersAsync(Request, cancellationToken: customer.Token);
        await EventuallyAsync(() => Inventory.Calls.Active, 1, "Inventory is working on it");
        await customer.CancelAsync();   // the customer closed the page

        (await Should.ThrowAsync<RpcException>(call.ResponseAsync)).StatusCode.ShouldBe(StatusCode.Cancelled);
        await EventuallyAsync(() => Inventory.Calls.Active, 0, "running calls in Inventory");
    }

    // --- Break 1 ---

    [Fact]
    public async Task Break_without_a_deadline_the_call_waits_until_inventory_wakes_up()
    {
        Fault.Hang();

        var call = CatalogClient.GetOffersAsync(Request, cancellationToken: Ct);
        await EventuallyAsync(() => Inventory.Calls.Active, 1, "Inventory is working on it");
        call.ResponseAsync.IsCompleted.ShouldBeFalse();

        Fault.Recover();   // nothing else would ever have ended it
        (await call).Offers.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Break_a_deadline_that_is_not_handed_on_leaves_the_second_hop_running()
    {
        Fault.Hang();
        await using var forgetful = await CatalogHost.StartAsync(Inventory.GrpcUrl, propagateDeadlines: false);
        var client = new CatalogPrices.CatalogPricesClient(Channel(forgetful.GrpcUrl));

        var call = client.GetOffersAsync(Request, deadline: DateTime.UtcNow.AddSeconds(1), cancellationToken: Ct);
        await EventuallyAsync(() => Inventory.Calls.Active, 1, "Inventory is working on it");
        (await Should.ThrowAsync<RpcException>(call.ResponseAsync)).StatusCode.ShouldBe(StatusCode.DeadlineExceeded);

        // The cart got its answer. Behind it, two services still work for nobody.
        forgetful.Calls.Active.ShouldBe(1);
        Inventory.Calls.Active.ShouldBe(1);

        Fault.Recover();
        await EventuallyAsync(() => forgetful.Calls.Active, 0, "running calls in Catalog");
    }
}
