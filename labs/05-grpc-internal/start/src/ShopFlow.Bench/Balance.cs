using System.Net.Http.Json;
using Grpc.Net.Client;
using ShopFlow.Cart;
using ShopFlow.Catalog;
using ShopFlow.Contracts.Catalog.V1;
using ShopFlow.Hosting;

namespace ShopFlow.Bench;

/// <summary>Break 2: three replicas of Catalog. Who gets the calls?</summary>
public static class Balance
{
    private const int Calls = 6000;

    public static async Task RunAsync()
    {
        Console.WriteLine($"{Calls} calls to 3 replicas of Catalog. Share of each replica:");
        Console.WriteLine($"{"",-44}{"A",8}{"B",8}{"C",8}   connections");
        await ThroughProxyAsync("gRPC, L4 balancer, 30 at a time", 30);
        await ThroughProxyAsync("gRPC, L4 balancer, 300 at a time", 300);
        await RestThroughProxyAsync("REST (HTTP/1.1), L4 balancer, 30 at a time", 30);
        await RoundRobinAsync("gRPC, client-side round_robin, 30 at a time", 30);
    }

    private static async Task ThroughProxyAsync(string name, int concurrency)
    {
        await using var replicas = await Replicas.StartAsync();
        using var proxy = new L4Proxy([.. replicas.Hosts.Select(h => h.Grpc)]);
        using var channel = GrpcChannel.ForAddress(proxy.Url);
        await CallAsync(channel, concurrency);
        Print(name, replicas.Hosts.Select(h => h.Calls.Total), string.Join(" / ", proxy.Connections));
    }

    private static async Task RestThroughProxyAsync(string name, int concurrency)
    {
        await using var replicas = await Replicas.StartAsync();
        using var proxy = new L4Proxy([.. replicas.Hosts.Select(h => h.Rest)]);
        using var http = new HttpClient { BaseAddress = proxy.Url };
        await Parallel.ForAsync(0, Calls, new ParallelOptions { MaxDegreeOfParallelism = concurrency },
            async (_, ct) => await http.GetFromJsonAsync<PriceDto>("/prices/SKU-000001", ct));
        Print(name, replicas.Hosts.Select(h => h.Get<PriceList>().Queries), string.Join(" / ", proxy.Connections));
    }

    private static async Task RoundRobinAsync(string name, int concurrency)
    {
        await using var replicas = await Replicas.StartAsync();
        using var channel = BalancedChannel.Create([.. replicas.Hosts.Select(h => h.Grpc)]);
        await CallAsync(channel, concurrency);
        Print(name, replicas.Hosts.Select(h => h.Calls.Total), "no proxy: one per replica");
    }

    private static async Task CallAsync(GrpcChannel channel, int concurrency)
    {
        var client = new CatalogPrices.CatalogPricesClient(channel);
        var request = new GetPriceRequest { Sku = "SKU-000001" };
        await client.GetPriceAsync(request);   // connect first: a burst on a channel without a connection sometimes opens two
        await Parallel.ForAsync(1, Calls, new ParallelOptions { MaxDegreeOfParallelism = concurrency },
            async (_, ct) => await client.GetPriceAsync(request, deadline: DateTime.UtcNow.AddSeconds(10), cancellationToken: ct));
    }

    private static void Print(string name, IEnumerable<int> calls, string connections) =>
        Console.WriteLine($"{name,-44}{string.Concat(calls.Select(c => $"{(double)c / Calls,8:P1}"))}   {connections}");
}

/// <summary>Three Catalogs in this process, each with its own port and its own counter.</summary>
public sealed class Replicas(ServiceHost[] hosts) : IAsyncDisposable
{
    public ServiceHost[] Hosts => hosts;

    public static async Task<Replicas> StartAsync(int count = 3) =>
        new(await Task.WhenAll(Enumerable.Range(0, count).Select(_ => CatalogHost.StartAsync(new Uri("http://localhost:1")))));

    public async ValueTask DisposeAsync() { foreach (var host in hosts) await host.DisposeAsync(); }
}
