using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Http;
using ShopFlow.Checkout;

namespace ShopFlow.Lab32.Tests;

/// <summary>What an experiment has found becomes a test: it runs in a second, at every pull request, without a cluster.</summary>
public sealed class CheckoutTests
{
    private sealed class Cache(TimeSpan delay) : IPriceCache
    {
        public int Asked;
        public async Task<decimal?> GetAsync(string product) { Interlocked.Increment(ref Asked); await Task.Delay(delay); return 10; }
        public Task SetAsync(string product, decimal price) => Task.CompletedTask;
    }

    private sealed class Store : IOrderStore
    {
        public readonly ConcurrentDictionary<Guid, string> Orders = new();
        public bool DiskIsFull;
        public Task<decimal?> PriceAsync(string product, CancellationToken ct) => Task.FromResult<decimal?>(10);
        public Task AddAsync(Guid id, PlaceOrder order, decimal amount, string status, CancellationToken ct)
        {
            if (DiskIsFull) throw new IOException("No space left on device");
            Orders[id] = status;
            return Task.CompletedTask;
        }
        public Task PaidAsync(Guid id, CancellationToken ct) { Orders[id] = "paid"; return Task.CompletedTask; }
        public Task<IReadOnlyList<Pending>> UnpaidAsync(TimeSpan olderThan, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<Pending>>([.. Orders.Where(o => o.Value == "pending").Select(o => new Pending(o.Key, "tok", 10))]);
    }

    private sealed class Payment(Func<int, HttpStatusCode?> answer) : HttpMessageHandler
    {
        public readonly ConcurrentQueue<(string Path, Dictionary<string, string> Headers)> Calls = new();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls.Enqueue((request.RequestUri!.AbsolutePath, request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value))));
            if (answer(Calls.Count) is { } status) return new(status);
            await Task.Delay(Timeout.Infinite, ct);                                 // a partition: no error, just silence
            throw new UnreachableException();
        }
    }

    private static WebApplicationFactory<Program> Shop(Store store, Payment payment, IPriceCache? cache = null, bool collect = false) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(host => host.ConfigureServices(services =>
        {
            foreach (var worker in services.Where(s => s.ServiceType == typeof(IHostedService) && s.ImplementationType?.Assembly == typeof(Program).Assembly && !(collect && s.ImplementationType.Name == "CollectLater")).ToArray()) services.Remove(worker);
            services.Replace(ServiceDescriptor.Singleton<IOrderStore>(store));
            services.Replace(ServiceDescriptor.Singleton(cache ?? new Cache(TimeSpan.Zero)));
            services.ConfigureAll<HttpClientFactoryOptions>(options => options.HttpMessageHandlerBuilderActions.Add(builder => builder.PrimaryHandler = payment));
        }));

    private static async Task<(HttpStatusCode Status, TimeSpan Time)> Buy(HttpClient customer)
    {
        var watch = Stopwatch.StartNew();
        using var answer = await customer.PostAsJsonAsync("/orders", new { customer = "c1", product = "p1", card = "tok" }, TestContext.Current.CancellationToken);
        return (answer.StatusCode, watch.Elapsed);
    }

    [Fact]
    public async Task A_good_day()
    {
        var store = new Store();
        await using var shop = Shop(store, new(_ => HttpStatusCode.NoContent));
        (await Buy(shop.CreateClient())).Status.ShouldBe(HttpStatusCode.Created);
        store.Orders.Values.ShouldBe(["paid"]);
    }

    [Fact]
    public async Task Experiment_2_a_slow_cache_is_a_broken_cache()
    {
        var cache = new Cache(TimeSpan.FromSeconds(2));
        await using var shop = Shop(new(), new(_ => HttpStatusCode.NoContent), cache);
        var customer = shop.CreateClient();
        await Buy(customer);                                                         // the first one pays for the start
        var times = new List<TimeSpan>();
        for (var n = 0; n < 30 && times.All(t => t < TimeSpan.FromSeconds(1)); n++) times.Add((await Buy(customer)).Time);
        times.Max().ShouldBeLessThan(TimeSpan.FromMilliseconds(500));
        cache.Asked.ShouldBeLessThan(25, "after a few of them the breaker leaves the cache alone");
    }

    [Fact]
    public async Task Experiment_1_a_call_that_hits_a_dying_pod_is_repeated_with_the_same_id()
    {
        var payment = new Payment(call => call == 1 ? HttpStatusCode.BadGateway : HttpStatusCode.NoContent);
        await using var shop = Shop(new(), payment);
        (await Buy(shop.CreateClient())).Status.ShouldBe(HttpStatusCode.Created);
        payment.Calls.Select(c => c.Path).Distinct().Count().ShouldBe(1);
        payment.Calls.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Experiment_4_when_payment_is_silent_the_order_is_accepted_within_a_second()
    {
        var store = new Store();
        await using var shop = Shop(store, new(_ => null));
        var (status, time) = await Buy(shop.CreateClient());
        status.ShouldBe(HttpStatusCode.Accepted);
        time.ShouldBeLessThan(TimeSpan.FromSeconds(3));                              // 0.8 s, and some time for the start of the shop
        store.Orders.Values.ShouldBe(["pending"]);
    }

    [Fact]
    public async Task Experiment_4_the_money_comes_later()
    {
        var store = new Store();
        var silent = true;
        await using var shop = Shop(store, new(_ => silent ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.NoContent), collect: true);
        await Buy(shop.CreateClient());
        silent = false;
        for (var n = 0; n < 60 && !store.Orders.Values.All(s => s == "paid"); n++) await Task.Delay(100, TestContext.Current.CancellationToken);
        store.Orders.Values.ShouldBe(["paid"]);
    }

    [Fact]
    public async Task Experiment_5_nobody_pays_for_an_order_that_cannot_be_written()
    {
        var payment = new Payment(_ => HttpStatusCode.NoContent);
        await using var shop = Shop(new() { DiskIsFull = true }, payment);
        (await Buy(shop.CreateClient())).Status.ShouldBe(HttpStatusCode.InternalServerError);
        payment.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task Experiment_6_checkout_sends_a_length_of_time()
    {
        var payment = new Payment(_ => HttpStatusCode.NoContent);
        await using var shop = Shop(new(), payment);
        await Buy(shop.CreateClient());
        int.Parse(payment.Calls.Single().Headers.GetValueOrDefault("X-Timeout-Ms") ?? "0").ShouldBeInRange(1, 1000);
    }
}
