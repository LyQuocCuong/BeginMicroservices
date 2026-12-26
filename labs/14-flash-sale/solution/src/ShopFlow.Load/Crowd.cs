using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Http.Json;
using Npgsql;
using ShopFlow.FlashSale;

namespace ShopFlow.Load;

/// <param name="Second">When the customer clicked, in seconds since the start.</param>
/// <param name="Milliseconds">Until the final answer, waiting room included.</param>
public sealed record Click(long Customer, double Second, string Outcome, double Milliseconds, double BuyMilliseconds);

/// <summary>
/// Open-loop load: people click at a fixed rate, whether or not the shop has answered the earlier ones, and leave after 10 seconds.
/// Next to them, other customers look at an ordinary product page, and a sampler counts the busy database connections.
/// </summary>
public sealed class Crowd
{
    private readonly ConcurrentBag<Click> _clicks = [];
    private readonly ConcurrentBag<(double Second, int Status, double Milliseconds)> _pages = [];
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private int _peakBusy;

    public double Now => _clock.Elapsed.TotalSeconds;
    public IReadOnlyCollection<Click> Clicks => _clicks;
    public int PeakBusyConnections => _peakBusy;

    /// <summary>Every 20th click is a double click: the same customer again, at the same moment.</summary>
    public Task ClickAsync(int clicks, double seconds, bool room = false) => ArriveAsync(clicks, seconds, i => VisitAsync(1 + (i % 20 == 19 ? i - 1 : i), Shop.Urls[i % 2], room));

    public Task LookAtProductsAsync(int perSecond, double seconds) => ArriveAsync((int)(perSecond * seconds), seconds, LookAsync);

    private static async Task ArriveAsync(int count, double seconds, Func<int, Task> arrive)
    {
        var clock = Stopwatch.StartNew();
        var open = new Task[count];
        for (var i = 0; i < count;)
        {
            for (var due = Math.Min(count, (int)(clock.Elapsed.TotalSeconds / seconds * count) + 1); i < due; i++)
            {
                var number = i;
                open[i] = Task.Run(() => arrive(number));
            }
            await Task.Delay(1);
        }
        await Task.WhenAll(open);
    }

    private async Task VisitAsync(long customer, string url, bool room)
    {
        var (second, started) = (Now, Stopwatch.GetTimestamp());
        string? pass = null;
        while (room && pass is null)
        {
            var place = (await Shop.Browser.GetFromJsonAsync<QueuePlace>($"{url}/sale/queue/{customer}"))!;
            if (place.SoldOut) { _clicks.Add(new(customer, second, "SentHome", Stopwatch.GetElapsedTime(started).TotalMilliseconds, 0)); return; }
            if ((pass = place.Pass) is null) await Task.Delay(Random.Shared.Next(800, 1200));
        }
        var buying = Stopwatch.GetTimestamp();
        var outcome = await Shop.BuyAsync(url, customer, pass);
        _clicks.Add(new(customer, second, outcome, Stopwatch.GetElapsedTime(started).TotalMilliseconds, Stopwatch.GetElapsedTime(buying).TotalMilliseconds));
    }

    private async Task LookAsync(int i)
    {
        var (second, started, status) = (Now, Stopwatch.GetTimestamp(), 0);
        using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            using var response = await Shop.Browser.GetAsync($"{Shop.Urls[i % 2]}/products/{1 + i % 1000}", patience.Token);
            status = (int)response.StatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException) { }   // status 0: left or refused
        _pages.Add((second, status, Stopwatch.GetElapsedTime(started).TotalMilliseconds));
    }

    public async Task WatchConnectionsAsync(CancellationToken stop)
    {
        await using var connection = new NpgsqlConnection($"{Shop.Database};Pooling=false;Application Name=watcher");
        await connection.OpenAsync(CancellationToken.None);
        while (!stop.IsCancellationRequested)
        {
            var busy = await connection.ScalarAsync<int>("SELECT count(*)::int FROM pg_stat_activity WHERE application_name = 'shop' AND state <> 'idle'", CancellationToken.None);
            _peakBusy = Math.Max(_peakBusy, busy);
            await Task.Delay(25, CancellationToken.None);
        }
    }

    public (double P50, double P99, int Failed, int Count) Pages(double from, double to)
    {
        var pages = _pages.Where(p => p.Second >= from && p.Second < to).ToArray();
        var times = pages.Select(p => p.Milliseconds).ToArray();
        return (Percentile(times, .5), Percentile(times, .99), pages.Count(p => p.Status != 200), pages.Length);
    }

    public static double Percentile(IEnumerable<double> values, double p)
    {
        var sorted = values.Order().ToArray();
        return sorted.Length == 0 ? 0 : sorted[(int)Math.Min(sorted.Length - 1, sorted.Length * p)];
    }
}
