using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using Google.Protobuf;
using Grpc.Core;
using Grpc.Net.Client;
using Npgsql;
using ShopFlow.Catalog;
using ShopFlow.Contracts.Catalog.V1;
using ShopFlow.Tests;
using StackExchange.Redis;

namespace ShopFlow.Component.Tests;

/// <summary>Real replicas of Catalog on one database and one Redis (Lab 13).</summary>
public sealed class CatalogCacheTests(Stores stores) : IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly List<ServiceHost> _replicas = [];
    private string _database = null!;

    public async ValueTask InitializeAsync()
    {
        _database = await stores.NewDatabaseAsync(Ct);
        await using var redis = await ConnectionMultiplexer.ConnectAsync(stores.Redis.GetConnectionString() + ",allowAdmin=true");
        await redis.GetServers()[0].FlushAllDatabasesAsync();
    }

    public ValueTask DisposeAsync()
    {
        _replicas.ForEach(r => r.Dispose());
        return default;
    }

    [Fact]
    public async Task A_new_price_is_seen_on_every_replica()
    {
        var replicas = await ReplicasAsync(2);
        foreach (var replica in replicas) (await PriceOnPageAsync(replica)).ShouldBe(250_000);

        (await ChangePriceAsync(replicas[0], 199_000)).ShouldBe(HttpStatusCode.NoContent);

        (await PriceOnPageAsync(replicas[0])).ShouldBe(199_000);   // at once
        // The TTL is a minute: within these seconds only the message can have done it.
        await Eventually.HoldsAsync(async () => (await PriceOnPageAsync(replicas[1])).ShouldBe(199_000), Ct, seconds: 10);
        (await replicas[1].Client.GetFromJsonAsync<Product[]>("/products", Ct))!.Single(p => p.Sku == "CASE").Price.ShouldBe(199_000);
    }

    /// <summary>Somebody changes the table without telling anybody. The page is wrong for a minute, the bill never.</summary>
    [Fact]
    public async Task The_price_that_is_charged_does_not_come_from_the_cache()
    {
        var catalog = (await ReplicasAsync(1))[0];
        await PriceOnPageAsync(catalog);
        await SqlAsync("UPDATE products SET price = 300000 WHERE sku = 'CASE'");

        (await PriceOnPageAsync(catalog)).ShouldBe(250_000);
        (await ChargedPriceAsync(catalog)).ShouldBe(300_000);
    }

    [Fact]
    public async Task Without_Redis_pages_are_served_and_prices_can_be_changed()
    {
        var catalog = (await ReplicasAsync(1, ("ConnectionStrings:redis", "127.0.0.1:1")))[0];
        var started = Stopwatch.StartNew();

        (await PriceOnPageAsync(catalog)).ShouldBe(250_000);
        (await ChangePriceAsync(catalog, 199_000)).ShouldBe(HttpStatusCode.NoContent);
        (await PriceOnPageAsync(catalog)).ShouldBe(199_000);
        (await ChargedPriceAsync(catalog)).ShouldBe(199_000);

        started.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(4));   // nobody waited for the 5 second timeouts of the Redis client
    }

    /// <summary>After a few failures nobody asks Redis any more, and that is another exception than "Redis does not answer". The price is saved already.</summary>
    [Fact]
    public async Task A_price_can_be_changed_while_the_circuit_to_Redis_is_open()
    {
        var catalog = (await ReplicasAsync(1, ("ConnectionStrings:redis", "127.0.0.1:1")))[0];
        for (var i = 0; i < 12; i++) await catalog.Client.GetAsync($"/products/UNKNOWN-{i}", Ct);

        (await ChangePriceAsync(catalog, 199_000)).ShouldBe(HttpStatusCode.NoContent);
        (await PriceOnPageAsync(catalog)).ShouldBe(199_000);
    }

    [Fact]
    public async Task When_the_database_is_stuck_known_pages_are_shown_and_new_ones_are_refused_at_once()
    {
        var catalog = (await ReplicasAsync(1, ("Cache:Ttl", "00:00:01"), ("Cache:MaxPageQueries", "1"), ("Cache:MaxWaitingPageQueries", "0")))[0];
        await PriceOnPageAsync(catalog);
        await Task.Delay(1300, Ct);   // the TTL plus 20% is over

        await using var other = new NpgsqlConnection(_database);
        await other.OpenAsync(Ct);
        await using var stuck = await other.BeginTransactionAsync(Ct);
        await new NpgsqlCommand("LOCK TABLE products IN ACCESS EXCLUSIVE MODE", other, stuck).ExecuteNonQueryAsync(Ct);

        // Unknown pages: one place at the gate, no queue. Whoever got the place hangs, the others hear "busy" at once.
        var unknown = new[] { "PHONE", "CHARGER", "NO-SUCH-THING" }.Select(sku => catalog.Client.GetAsync($"/products/{sku}", Ct)).ToList();
        await Eventually.HoldsAsync(() => { unknown.Count(u => u.IsCompleted).ShouldBeGreaterThanOrEqualTo(2); return Task.CompletedTask; }, Ct, seconds: 3);
        foreach (var answer in unknown.Where(u => u.IsCompletedSuccessfully).Select(u => u.Result))
        {
            answer.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
            answer.Headers.RetryAfter.ShouldNotBeNull();
        }

        (await PriceOnPageAsync(catalog)).ShouldBe(250_000);   // a known page: old, but there
    }

    private async Task<IReadOnlyList<ServiceHost>> ReplicasAsync(int count, params (string, string)[] settings)
    {
        await using var redis = await ConnectionMultiplexer.ConnectAsync(stores.Redis.GetConnectionString());
        var server = redis.GetServers()[0];
        var listening = await ListenersAsync();
        for (var i = 0; i < count; i++)
            _replicas.Add(await ServiceHost.For<ProductStore>(null,
                [("ConnectionStrings:database", _database), ("ConnectionStrings:redis", stores.Redis.GetConnectionString()), .. settings]).SignIn("prices.write", "price-manager").ReadyAsync(Ct));

        // Every replica listens for changes, but the start does not wait for that. This test must.
        if (settings.All(s => s.Item1 != "ConnectionStrings:redis"))
            await Eventually.HoldsAsync(async () => (await ListenersAsync()).ShouldBe(listening + count), Ct);
        return _replicas;

        async Task<long> ListenersAsync() => await server.SubscriptionSubscriberCountAsync(RedisChannel.Literal("catalog:invalidate"));
    }

    private static async Task<decimal> PriceOnPageAsync(ServiceHost catalog) => (await catalog.Client.GetFromJsonAsync<Product>("/products/CASE", Ct))!.Price;

    private static async Task<HttpStatusCode> ChangePriceAsync(ServiceHost catalog, decimal price) =>
        (await catalog.Client.PutAsJsonAsync("/products/CASE/price", new NewPrice(price), Ct)).StatusCode;

    /// <summary>What Ordering does. By hand, because Catalog's assembly only contains the server side of the contract.</summary>
    private static async Task<decimal> ChargedPriceAsync(ServiceHost catalog)
    {
        var getPrices = new Method<GetPricesRequest, GetPricesResponse>(MethodType.Unary, "shopflow.catalog.v1.CatalogPrices", "GetPrices",
            Marshallers.Create(r => r.ToByteArray(), GetPricesRequest.Parser.ParseFrom), Marshallers.Create(r => r.ToByteArray(), GetPricesResponse.Parser.ParseFrom));
        using var channel = GrpcChannel.ForAddress(catalog.Client.BaseAddress!, new GrpcChannelOptions { HttpClient = catalog.Client });
        var answer = await channel.CreateCallInvoker().AsyncUnaryCall(getPrices, null, new CallOptions(cancellationToken: Ct), new GetPricesRequest { Skus = { "CASE" } });
        return answer.Prices.ShouldHaveSingleItem().Amount;
    }

    private async Task SqlAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(_database);
        await connection.OpenAsync(Ct);
        await new NpgsqlCommand(sql, connection).ExecuteNonQueryAsync(Ct);
    }
}
