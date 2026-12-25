using Grpc.Core;
using ShopFlow.Bench;
using ShopFlow.Cart;
using ShopFlow.Catalog;
using ShopFlow.Contracts.Catalog.V1;

namespace ShopFlow.Lab05.Tests;

public sealed class PriceTests : ShopTest
{
    [Fact]
    public async Task One_by_one_asks_catalog_forty_times_whatever_the_protocol()
    {
        var rest = await Cart().RestOneByOneAsync(CartSkus, Ct);
        Prices.Queries.ShouldBe(40);

        var grpc = await Cart().GrpcOneByOneAsync(CartSkus, Ct);
        Prices.Queries.ShouldBe(80);   // gRPC alone does not fix the N+1

        grpc.ShouldBe(rest);
    }

    [Fact]
    public async Task Parallel_is_still_forty_calls()
    {
        var rest = await Cart().RestParallelAsync(CartSkus, Ct);
        var grpc = await Cart().GrpcParallelAsync(CartSkus, Ct);

        Prices.Queries.ShouldBe(80);
        grpc.ShouldBe(rest);
    }

    [Fact]
    public async Task Rest_batch_gets_forty_prices_with_one_query()
    {
        var prices = await Cart().RestBatchAsync(CartSkus, Ct);

        prices.Select(p => p.Sku).ShouldBe(CartSkus);
        Prices.Queries.ShouldBe(1);
    }

    [Fact]
    public async Task Server_batch_answers_forty_prices_with_one_query()
    {
        var response = await CatalogClient.GetPricesAsync(new GetPricesRequest { Skus = { CartSkus } }, cancellationToken: Ct);

        response.Prices.Select(p => p.Sku).ShouldBe(CartSkus);
        response.Prices.ShouldAllBe(p => p.HasPriceCents && p.PriceCents > 0 && p.Currency == "USD");
        response.UnknownSkus.ShouldBeEmpty();
        Prices.Queries.ShouldBe(1);   // a loop over GetPrice inside the server would be the same N+1, one layer deeper
    }

    [Fact]
    public async Task One_unknown_product_does_not_break_the_cart()
    {
        var response = await CatalogClient.GetPricesAsync(new GetPricesRequest { Skus = { "SKU-000001", "UNICORN", "SKU-000002" } }, cancellationToken: Ct);

        response.Prices.Select(p => p.Sku).ShouldBe(["SKU-000001", "SKU-000002"]);
        response.UnknownSkus.ShouldBe(["UNICORN"]);
    }

    [Fact]
    public async Task A_batch_has_a_limit()
    {
        var tooMany = Enumerable.Range(1, CatalogService.MaxBatch + 1).Select(i => $"SKU-{i:D6}");

        var error = await Should.ThrowAsync<RpcException>(
            CatalogClient.GetPricesAsync(new GetPricesRequest { Skus = { tooMany } }, cancellationToken: Ct).ResponseAsync);

        error.StatusCode.ShouldBe(StatusCode.InvalidArgument);
        Prices.Queries.ShouldBe(0);
    }

    [Fact]
    public async Task Cart_gets_all_prices_with_one_grpc_call()
    {
        var expected = await Cart().RestBatchAsync(CartSkus, Ct);
        var before = Catalog.Calls.Total;

        var prices = await Cart().GrpcBatchAsync(CartSkus, Ct);

        prices.ShouldBe(expected);
        (Catalog.Calls.Total - before).ShouldBe(1);
    }

    [Fact]
    public async Task Cart_never_waits_longer_than_its_time_limit()
    {
        // The time limit is already used up: the call must fail at once instead of asking Catalog anyway.
        var error = await Should.ThrowAsync<RpcException>(Cart(timeLimit: TimeSpan.Zero).GrpcBatchAsync(CartSkus, Ct));

        error.StatusCode.ShouldBe(StatusCode.DeadlineExceeded);
    }

    [Fact]
    public async Task Protobuf_is_smaller_on_the_wire_but_batching_saves_far_more()
    {
        var restOneByOne = await BytesAsync(cart => cart.RestOneByOneAsync(CartSkus, Ct));
        var restBatch = await BytesAsync(cart => cart.RestBatchAsync(CartSkus, Ct));
        var grpcBatch = await BytesAsync(cart => cart.GrpcBatchAsync(CartSkus, Ct));

        grpcBatch.ShouldBeLessThan(restBatch);
        (restOneByOne - restBatch).ShouldBeGreaterThan(restBatch - grpcBatch);
    }

    /// <summary>Bytes of ONE cart on a new connection, counted by a proxy in the middle.</summary>
    private async Task<long> BytesAsync(Func<CartPrices, Task> run)
    {
        using var rest = new L4Proxy([Catalog.Rest]);
        using var grpc = new L4Proxy([Catalog.Grpc]);
        using var http = new HttpClient { BaseAddress = rest.Url };
        using var channel = Grpc.Net.Client.GrpcChannel.ForAddress(grpc.Url);
        await run(new CartPrices(http, new(channel), TimeSpan.FromSeconds(10)));
        return rest.Sent + rest.Received + grpc.Sent + grpc.Received;
    }
}
