using System.Diagnostics;
using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace ShopFlow.Lab25.Tests;

/// <summary>What the app must do so that Kubernetes can move it around without anybody noticing.</summary>
public sealed class OrderingTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // A real Kestrel on a free port: the in-memory server has no connections that could be cut.
    private static WebApplicationFactory<Program> Shop(int warmUpSeconds)
    {
        var shop = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseSetting("WarmUpSeconds", $"{warmUpSeconds}").UseSetting("PriceListMb", "2"));
        shop.UseKestrel(o => o.Listen(IPAddress.Loopback, 0));   // UseKestrel(0) would listen on port 5000
        return shop;
    }

    private static async Task<HttpStatusCode> Status(HttpClient http, string path) => (await http.GetAsync(path, Ct)).StatusCode;

    private static async Task UntilOrdersAreTaken(HttpClient http)
    {
        var watch = Stopwatch.StartNew();
        while ((await http.PostAsync("/orders", null, Ct)).StatusCode != HttpStatusCode.Created)
        {
            watch.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(20));
            await Task.Delay(50, Ct);
        }
    }

    [Fact]
    public async Task Is_ready_only_when_it_can_take_an_order()
    {
        await using var shop = Shop(warmUpSeconds: 3);
        var http = shop.CreateClient();
        (await Status(http, "/health/ready")).ShouldBe(HttpStatusCode.ServiceUnavailable);
        await UntilOrdersAreTaken(http);
        (await Status(http, "/health/ready")).ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Is_alive_while_it_is_still_getting_ready()
    {
        await using var shop = Shop(warmUpSeconds: 30);
        var http = shop.CreateClient();
        (await http.PostAsync("/orders", null, Ct)).StatusCode.ShouldNotBe(HttpStatusCode.Created);
        (await Status(http, "/health/live")).ShouldBe(HttpStatusCode.OK, "Kubernetes would restart it again and again, and it would never get ready");
    }

    [Fact]
    public async Task Finishes_the_orders_it_has_begun_before_it_stops()
    {
        await using var shop = Shop(warmUpSeconds: 0);
        var http = shop.CreateClient();
        await UntilOrdersAreTaken(http);

        var orders = Enumerable.Range(0, 20).Select(_ => http.PostAsync("/orders", null, Ct)).ToArray();
        await Task.Delay(150, Ct);                                    // all of them are waiting for the payment provider now
        var stop = shop.Services.GetRequiredService<IHost>().StopAsync(Ct);   // what SIGTERM does

        foreach (var order in orders) (await order).StatusCode.ShouldBe(HttpStatusCode.Created);
        await stop;
    }
}
