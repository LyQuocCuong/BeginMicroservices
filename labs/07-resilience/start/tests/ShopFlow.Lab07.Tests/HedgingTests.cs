using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;

namespace ShopFlow.Lab07.Tests;

public sealed class HedgingTests(PostgresFixture postgres) : ShopTest(postgres)
{
    [Fact]
    public async Task A_slow_read_is_asked_twice_but_an_order_only_once()
    {
        var (reads, orders) = (0, 0);
        var finishOrder = new TaskCompletionSource();
        var orderArrived = new TaskCompletionSource();
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var stub = builder.Build();
        stub.MapGet("/orders/{id:guid}", async (CancellationToken ct) =>
        {
            if (Interlocked.Increment(ref reads) == 1) await Task.Delay(Timeout.Infinite, ct);   // the tired replica
            return "order";
        });
        stub.MapPut("/orders/{id:guid}", async () =>
        {
            Interlocked.Increment(ref orders);
            orderArrived.TrySetResult();
            await finishOrder.Task;
            return Results.Created();
        });
        var web = await StartWebAsync(await StartAsync(stub), ("Web:HedgeAfterMs", "50"));

        var checkout = CheckoutAsync(web);
        await orderArrived.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        // This read alone takes longer than the hedging delay, so the order above had every chance to be hedged as well.
        (await GetAsync($"{web}/orders/{Guid.NewGuid()}").WaitAsync(TimeSpan.FromSeconds(10), Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        finishOrder.SetResult();
        (await checkout).StatusCode.ShouldBe(HttpStatusCode.Created);

        reads.ShouldBe(2);
        orders.ShouldBe(1);
    }
}
