using System.Net;
using System.Net.Http.Json;
using ShopFlow.Testing;

namespace ShopFlow.Ordering.Tests;

/// <summary>What a customer and the neighbours see of Ordering. Every test starts its own Ordering, on its own database and queues.</summary>
public sealed class OrderTests(SharedInfrastructure shared) : IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private OrderingHost ordering = null!;

    public async ValueTask InitializeAsync() => ordering = await OrderingHost.StartAsync(shared);
    public ValueTask DisposeAsync() => ordering.DisposeAsync();

    [Fact]
    public async Task An_order_takes_its_price_from_Catalog_and_is_announced()
    {
        await using var ear = await Ear<OrderPlaced>.OnAsync(ordering.Bus, "order-placed");
        var order = await ordering.PlacedAsync(Ct, quantity: 10);
        order.Total.ShouldBe(1_757_500);
        order.Status.ShouldBe("AwaitingPayment");
        (await ear.HearsAsync(o => o.OrderId == order.Id, Ct)).Total.ShouldBe(1_757_500);
    }

    [Theory]
    [InlineData("NOPE", 1, HttpStatusCode.UnprocessableEntity)]
    [InlineData("TEA-01", 0, HttpStatusCode.BadRequest)]
    [InlineData("TEA-01", 1001, HttpStatusCode.BadRequest)]
    public async Task A_wrong_order_is_refused(string sku, int quantity, HttpStatusCode status) =>
        (await ordering.PlaceAsync(Ct, sku, quantity)).StatusCode.ShouldBe(status);

    [Fact]
    public async Task A_customer_sees_only_their_own_orders_oldest_first()
    {
        var first = await ordering.PlacedAsync(Ct);
        ordering.Clock.Advance(TimeSpan.FromMilliseconds(500));
        var second = await ordering.PlacedAsync(Ct, quantity: 2);
        await ordering.PlacedAsync(Ct, customer: "C-2000");
        var mine = await ordering.Http.GetFromJsonAsync<List<Order>>("/customers/C-1042/orders", Ct);
        mine!.Select(o => o.Id).ShouldBe([first.Id, second.Id]);
    }

    [Fact]
    public async Task Money_makes_an_order_paid_and_the_same_news_twice_changes_nothing()
    {
        await using var ear = await Ear<RefundRequested>.OnAsync(ordering.Bus, "refund-requested");
        var (order, last) = (await ordering.PlacedAsync(Ct), await ordering.PlacedAsync(Ct));
        await ordering.Bus.SendAsync("payment-received", new PaymentReceived(order.Id, order.Total), Ct);
        await ordering.Bus.SendAsync("payment-received", new PaymentReceived(order.Id, order.Total), Ct);
        await ordering.Bus.SendAsync("payment-received", new PaymentReceived(last.Id, last.Total), Ct);

        await ordering.OrderBecomesAsync(last.Id, "Paid", Ct);   // the queue is in order, so the two before it are done
        (await ordering.OrderAsync(order.Id, Ct)).Status.ShouldBe("Paid");
        ear.Heard.ShouldBeEmpty();
    }

    [Fact]
    public async Task Nobody_paid_for_15_minutes_so_the_order_is_cancelled_and_late_money_goes_back()
    {
        await using var ear = await Ear<RefundRequested>.OnAsync(ordering.Bus, "refund-requested");
        var order = await ordering.PlacedAsync(Ct);
        ordering.Clock.Advance(TimeSpan.FromMinutes(14));
        var later = await ordering.PlacedAsync(Ct);
        ordering.Clock.Advance(TimeSpan.FromMinutes(1));

        await ordering.OrderBecomesAsync(order.Id, "Cancelled", Ct);
        (await ordering.OrderAsync(later.Id, Ct)).Status.ShouldBe("AwaitingPayment");   // one minute old

        await ordering.Bus.SendAsync("payment-received", new PaymentReceived(order.Id, order.Total), Ct);
        (await ear.HearsAsync(r => r.OrderId == order.Id, Ct)).Amount.ShouldBe(order.Total);
        await ordering.OrderBecomesAsync(order.Id, "Refunded", Ct);
    }
}
