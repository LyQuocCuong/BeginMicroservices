using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http.Json;
using Google.Protobuf;
using Grpc.Net.Client;
using ShopFlow.Cart;
using ShopFlow.Catalog;
using ShopFlow.Contracts.Catalog.V1;
using ShopFlow.Hosting;

namespace ShopFlow.Bench;

/// <summary>The cart page: 40 prices, six ways. First on plain loopback, then with a network round trip added by the proxy.</summary>
public static class Compare
{
    private const int Items = 40;
    private const int Rounds = 5;
    private static readonly TimeSpan Turn = TimeSpan.FromSeconds(0.4);

    public static async Task RunAsync()
    {
        await using var catalog = await CatalogHost.StartAsync(new Uri("http://localhost:1"));   // Inventory is not needed here
        var skus = Enumerable.Range(1, Items).Select(i => $"SKU-{i * 20:D6}").ToArray();

        // The hosts are warm before anything counts: JIT and tiered compilation would punish whoever goes first.
        using (var warm = new Lane(catalog, TimeSpan.Zero))
            for (var round = 0; round < 2; round++)
                foreach (var (_, run) in warm.Ways) await MeasureAsync(run, skus, workers: 4, TimeSpan.FromSeconds(0.5));

        using (var direct = new Lane(catalog, TimeSpan.Zero))
        {
            var alone = await MeasureInTurnsAsync(direct, skus, workers: 1);
            var busy = await MeasureInTurnsAsync(direct, skus, workers: 16);
            Console.WriteLine("Loopback, no network delay");
            Console.WriteLine($"{"",-20}{"p50 ms",10}{"p99 ms",10}{"carts/s, 16 users",20}");
            for (var i = 0; i < alone.Length; i++)
                Console.WriteLine($"{direct.Ways[i].Name,-20}{At(alone[i], 0.50),10:F2}{At(alone[i], 0.99),10:F2}{busy[i].Length / (Rounds * Turn.TotalSeconds),20:F0}");
        }

        // One user only: with 16, the proxy would be measured instead of the calls.
        using (var far = new Lane(catalog, TimeSpan.FromMilliseconds(2)))
        {
            var alone = await MeasureInTurnsAsync(far, skus, workers: 1);
            Console.WriteLine();
            Console.WriteLine("2 ms network round trip");
            Console.WriteLine($"{"",-20}{"p50 ms",10}{"p99 ms",10}");
            for (var i = 0; i < alone.Length; i++)
                Console.WriteLine($"{far.Ways[i].Name,-20}{At(alone[i], 0.50),10:F2}{At(alone[i], 0.99),10:F2}");
        }

        await PrintBytesAsync(catalog, skus);
    }

    /// <summary>All ways take short turns, so that a busy moment of the machine hits each of them and not only one.</summary>
    private static async Task<double[][]> MeasureInTurnsAsync(Lane lane, string[] skus, int workers)
    {
        var times = lane.Ways.Select(_ => new List<double>()).ToArray();
        foreach (var (_, run) in lane.Ways) await run(skus, CancellationToken.None);   // open the connections
        for (var round = 0; round < Rounds; round++)
            for (var i = 0; i < times.Length; i++)
                times[i].AddRange(await MeasureAsync(lane.Ways[i].Run, skus, workers, Turn));
        return [.. times.Select(t => t.Order().ToArray())];
    }

    private static async Task<double[]> MeasureAsync(
        Func<IReadOnlyList<string>, CancellationToken, Task<IReadOnlyList<CartPrice>>> run, string[] skus, int workers, TimeSpan duration)
    {
        var stop = Stopwatch.GetTimestamp() + (long)(duration.TotalSeconds * Stopwatch.Frequency);
        var results = await Task.WhenAll(Enumerable.Range(0, workers).Select(_ => Task.Run(async () =>
        {
            var times = new List<double>();
            while (Stopwatch.GetTimestamp() < stop)
            {
                var start = Stopwatch.GetTimestamp();
                var prices = await run(skus, CancellationToken.None);
                if (prices.Count != Items) throw new InvalidOperationException($"{prices.Count} prices instead of {Items}");
                times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            }
            return times;
        })));
        return [.. results.SelectMany(t => t)];
    }

    private static double At(double[] sorted, double percentile) => sorted[(int)((sorted.Length - 1) * percentile)];

    private static async Task PrintBytesAsync(ServiceHost catalog, string[] skus)
    {
        Console.WriteLine();
        Console.WriteLine("Bytes on the wire for one cart, HTTP headers included (counted by the proxy)");
        Console.WriteLine($"{"",-20}{"sent",10}{"received",10}{"total",10}");
        using var lane = new Lane(catalog, TimeSpan.Zero, countBytes: true);
        foreach (var (name, run) in lane.Ways)
        {
            for (var i = 0; i < 20; i++) await run(skus, CancellationToken.None);   // connections are open, handshakes are over
            await Task.Delay(100);
            var (sent, received) = lane.Bytes;
            for (var i = 0; i < 50; i++) await run(skus, CancellationToken.None);
            await Task.Delay(100);
            (sent, received) = ((lane.Bytes.Sent - sent) / 50, (lane.Bytes.Received - received) / 50);
            Console.WriteLine($"{name,-20}{sent,10:N0}{received,10:N0}{sent + received,10:N0}");
        }

        using var http = new HttpClient { BaseAddress = catalog.RestUrl };
        var json = await (await http.PostAsJsonAsync("/prices/batch", new { skus })).Content.ReadAsByteArrayAsync();
        using var channel = GrpcChannel.ForAddress(catalog.GrpcUrl);
        var protobuf = (await new CatalogPrices.CatalogPricesClient(channel).GetPricesAsync(new GetPricesRequest { Skus = { skus } })).ToByteArray();
        Console.WriteLine();
        Console.WriteLine("Body of the batch response only");
        Console.WriteLine($"{"JSON",-20}{json.Length,10:N0}{"gzip",10}{Gzip(json),10:N0}");
        Console.WriteLine($"{"Protobuf",-20}{protobuf.Length,10:N0}{"gzip",10}{Gzip(protobuf),10:N0}");
    }

    private static long Gzip(byte[] data)
    {
        using var target = new MemoryStream();
        using (var gzip = new GZipStream(target, CompressionLevel.Optimal, leaveOpen: true)) gzip.Write(data);
        return target.Length;
    }

    /// <summary>A client of each kind, directly or through proxies.</summary>
    private sealed class Lane : IDisposable
    {
        private readonly L4Proxy? _restProxy, _grpcProxy;
        private readonly HttpClient _http;
        private readonly GrpcChannel _channel;

        public Lane(ServiceHost catalog, TimeSpan roundTrip, bool countBytes = false)
        {
            if (countBytes || roundTrip > TimeSpan.Zero)
                (_restProxy, _grpcProxy) = (new L4Proxy([catalog.Rest], roundTrip), new L4Proxy([catalog.Grpc], roundTrip));
            _http = new HttpClient { BaseAddress = _restProxy?.Url ?? catalog.RestUrl };
            _channel = GrpcChannel.ForAddress(_grpcProxy?.Url ?? catalog.GrpcUrl);
            var cart = new CartPrices(_http, new CatalogPrices.CatalogPricesClient(_channel), TimeSpan.FromSeconds(10));
            Ways =
            [
                ("REST one by one", cart.RestOneByOneAsync),
                ("REST parallel", cart.RestParallelAsync),
                ("REST batch", cart.RestBatchAsync),
                ("gRPC one by one", cart.GrpcOneByOneAsync),
                ("gRPC parallel", cart.GrpcParallelAsync),
                ("gRPC batch", cart.GrpcBatchAsync),
            ];
        }

        public (string Name, Func<IReadOnlyList<string>, CancellationToken, Task<IReadOnlyList<CartPrice>>> Run)[] Ways { get; }
        public (long Sent, long Received) Bytes => (_restProxy!.Sent + _grpcProxy!.Sent, _restProxy.Received + _grpcProxy.Received);

        public void Dispose()
        {
            _http.Dispose();
            _channel.Dispose();
            _restProxy?.Dispose();
            _grpcProxy?.Dispose();
        }
    }
}
