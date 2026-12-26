using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Http.Json;

namespace ShopFlow.Load;

/// <param name="Second">When the customer clicked, in seconds since the start.</param>
public sealed record Visit(string Page, double Second, int Status, double Milliseconds);

/// <summary>
/// Open-loop load: customers arrive at a fixed rate, whether or not the shop has answered the earlier ones, and leave after 5 seconds.
/// Next to it, a sampler reads the page query counter of the replicas twice per second.
/// </summary>
public sealed class Customers
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);
    private readonly ConcurrentBag<Visit> _visits = [];
    private readonly ConcurrentDictionary<long, Task> _open = new();
    private readonly List<(double Second, long Queries)> _queries = [];
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private int _turn;

    public double Now => _clock.Elapsed.TotalSeconds;

    /// <summary>Popular products get most of the visits: a product number near 1 is much more likely than one near the end.</summary>
    public Task LookAsync(int products, int perSecond, double seconds) => ArriveAsync("page", perSecond, seconds, (url, ct) =>
        Replicas.Browser.GetAsync($"{url}/products/{1 + (int)(products * Math.Pow(Random.Shared.NextDouble(), 2))}", ct));

    public Task BuyAsync(int perSecond, double seconds) => ArriveAsync("checkout", perSecond, seconds, (url, ct) =>
        Replicas.Browser.PostAsJsonAsync($"{url}/checkout",
            new { orderId = Guid.CreateVersion7(), productId = 7, quantity = 1, customerId = 1, priceShown = 107_000 }, ct));

    public async Task WatchQueriesAsync(double seconds)
    {
        while (Now < seconds)
        {
            try { _queries.Add((Now, await Replicas.StatAsync("page_queries"))); }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException) { }
            await Task.Delay(500);
        }
    }

    /// <summary>Waits for every customer who is still looking at a loading page.</summary>
    public Task LastOneOutAsync() => Task.WhenAll(_open.Values);

    private async Task ArriveAsync(string page, int perSecond, double seconds, Func<string, CancellationToken, Task<HttpResponseMessage>> click)
    {
        var started = Now;
        for (long arrived = 0; Now < seconds;)
        {
            for (var due = (long)((Now - started) * perSecond); arrived < due; arrived++)
            {
                var key = Random.Shared.NextInt64();
                var visit = Task.Run(() => VisitAsync(page, click));
                _open[key] = visit;
                _ = visit.ContinueWith(_ => _open.TryRemove(key, out Task? _), TaskScheduler.Default);
            }
            await Task.Delay(5);
        }
    }

    private async Task VisitAsync(string page, Func<string, CancellationToken, Task<HttpResponseMessage>> click)
    {
        var (second, started, status) = (Now, Stopwatch.GetTimestamp(), 0);
        var url = Replicas.Urls[(uint)Interlocked.Increment(ref _turn) % Replicas.Urls.Length];
        using var patience = new CancellationTokenSource(Patience);
        try
        {
            using var response = await click(url, patience.Token);
            status = (int)response.StatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException) { }   // status 0: left or refused
        _visits.Add(new Visit(page, second, status, Stopwatch.GetElapsedTime(started).TotalMilliseconds));
    }

    public Summary Summarize(string page, double from, double to) =>
        new([.. _visits.Where(v => v.Page == page && v.Second >= from && v.Second < to)]);

    /// <summary>Page queries in this period, and the highest rate over about one second.</summary>
    public (long Total, int Peak) Queries(double from, double to)
    {
        var samples = _queries.Where(q => q.Second >= from && q.Second <= to).ToArray();
        if (samples.Length < 3) return (0, 0);
        var peak = Enumerable.Range(2, samples.Length - 2)
            .Max(i => (samples[i].Queries - samples[i - 2].Queries) / (samples[i].Second - samples[i - 2].Second));
        return (samples[^1].Queries - samples[0].Queries, (int)Math.Round(peak));
    }
}

public sealed class Summary(Visit[] visits)
{
    private readonly double[] _sorted = [.. visits.Select(v => v.Milliseconds).Order()];

    public int Count => visits.Length;
    public double Percent(params int[] statuses) => visits.Length == 0 ? 0 : 100.0 * visits.Count(v => statuses.Contains(v.Status)) / visits.Length;
    public double Percentile(double p) => _sorted.Length == 0 ? 0 : _sorted[(int)Math.Min(_sorted.Length - 1, _sorted.Length * p)];
}
