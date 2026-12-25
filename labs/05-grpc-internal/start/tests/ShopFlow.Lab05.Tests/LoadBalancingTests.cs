using Grpc.Net.Client;
using ShopFlow.Bench;
using ShopFlow.Cart;
using ShopFlow.Contracts.Catalog.V1;

namespace ShopFlow.Lab05.Tests;

public sealed class LoadBalancingTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Break_behind_an_l4_balancer_one_replica_gets_every_call()
    {
        await using var replicas = await Replicas.StartAsync();
        using var proxy = new L4Proxy([.. replicas.Hosts.Select(h => h.Grpc)]);
        using var channel = GrpcChannel.ForAddress(proxy.Url);

        await CallAsync(channel, 1);     // a burst on a channel without a connection sometimes opens two
        await CallAsync(channel, 299);

        proxy.Connections.ShouldBe([1, 0, 0]);
        Calls(replicas).ShouldBe([300, 0, 0]);
    }

    [Fact]
    public async Task Round_robin_gives_every_replica_its_share()
    {
        await using var replicas = await Replicas.StartAsync();
        using var channel = BalancedChannel.Create([.. replicas.Hosts.Select(h => h.Grpc)]);
        await WarmUpAsync(channel, replicas.Hosts.Length, replicas);
        var before = Calls(replicas);

        await CallAsync(channel, 300);

        Calls(replicas).Zip(before, (after, b) => after - b).ShouldAllBe(share => share >= 90 && share <= 110);
    }

    [Fact]
    public async Task Round_robin_goes_on_without_a_replica_that_stopped()
    {
        await using var replicas = await Replicas.StartAsync();
        using var channel = BalancedChannel.Create([.. replicas.Hosts.Select(h => h.Grpc)]);
        await WarmUpAsync(channel, replicas.Hosts.Length, replicas);

        await replicas.Hosts[0].DisposeAsync();
        var before = replicas.Hosts[1..].Select(h => h.Calls.Total).ToArray();
        await CallAsync(channel, 100);

        replicas.Hosts[1..].Select(h => h.Calls.Total).Zip(before, (after, b) => after - b).ShouldAllBe(share => share >= 40);
    }

    /// <summary>round_robin uses the connections that are ready. Wait until all of them are.</summary>
    private static async Task WarmUpAsync(GrpcChannel channel, int count, Replicas replicas)
    {
        for (var i = 0; i < 1000 && replicas.Hosts.Count(h => h.Calls.Total > 0) < count; i++) await CallAsync(channel, 1);
        replicas.Hosts.Count(h => h.Calls.Total > 0).ShouldBe(count, "replicas that were reached");
    }

    private static int[] Calls(Replicas replicas) => [.. replicas.Hosts.Select(h => h.Calls.Total)];

    private static Task CallAsync(GrpcChannel channel, int calls)
    {
        var client = new CatalogPrices.CatalogPricesClient(channel);
        return Parallel.ForAsync(0, calls, new ParallelOptions { MaxDegreeOfParallelism = 10, CancellationToken = Ct }, async (_, ct) =>
            await client.GetPriceAsync(new GetPriceRequest { Sku = "SKU-000001" }, deadline: DateTime.UtcNow.AddSeconds(10), cancellationToken: ct));
    }
}
