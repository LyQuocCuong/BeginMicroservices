using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Http.Json;

namespace ShopFlow.Load;

/// <param name="Second">When the customer clicked, in seconds since the start.</param>
public sealed record Visit(string Page, double Second, int Status, double Milliseconds, Guid OrderId)
{
    public bool Ok => Status is >= 200 and < 300;
}

/// <summary>
/// Open-loop load: customers arrive at a fixed rate, whether or not the shop has answered the earlier ones. A closed loop
/// ("16 users, each waits for the answer") slows down together with the shop and hides exactly the problem we look for.
/// </summary>
/// <param name="patienceSeconds">After this time a customer closes the page.</param>
public sealed class Customers(int patienceSeconds = 5)
{
    private readonly ConcurrentBag<Visit> _visits = [];
    private readonly ConcurrentBag<double> _clicks = [];
    private readonly ConcurrentDictionary<long, Task> _open = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    public double Now => _clock.Elapsed.TotalSeconds;
    public IReadOnlyCollection<Visit> Visits => _visits;

    public Task HomeAsync(int perSecond, CancellationToken stop) => ArriveAsync("home", perSecond, stop, (_, ct) => Shop.Browser.GetAsync("/", ct));

    public Task CheckoutAsync(int perSecond, CancellationToken stop) => ArriveAsync("checkout", perSecond, stop, (id, ct) =>
        Shop.Browser.PostAsJsonAsync("/checkout", new { orderId = id, sku = "PHONE", total = 1_000_000 }, ct));

    public Task ReadOrderAsync(Guid order, int perSecond, CancellationToken stop) =>
        ArriveAsync("order", perSecond, stop, (_, ct) => Shop.Browser.GetAsync($"/orders/{order}", ct));

    /// <summary>Waits for every customer who is still looking at a loading page.</summary>
    public Task LastOneOutAsync() => Task.WhenAll(_open.Values);

    private async Task ArriveAsync(string page, int perSecond, CancellationToken stop, Func<Guid, CancellationToken, Task<HttpResponseMessage>> click)
    {
        var started = _clock.Elapsed;
        for (long arrived = 0; !stop.IsCancellationRequested;)
        {
            for (var due = (long)((_clock.Elapsed - started).TotalSeconds * perSecond); arrived < due; arrived++)
            {
                var key = Random.Shared.NextInt64();
                var visit = Task.Run(() => VisitAsync(page, click), CancellationToken.None);
                _open[key] = visit;
                _ = visit.ContinueWith(_ => _open.TryRemove(key, out Task? _), TaskScheduler.Default);
            }
            await Task.Delay(5, CancellationToken.None);
        }
    }

    private async Task VisitAsync(string page, Func<Guid, CancellationToken, Task<HttpResponseMessage>> click)
    {
        var (second, started, order, status) = (Now, Stopwatch.GetTimestamp(), Guid.CreateVersion7(), 0);
        _clicks.Add(second);
        using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(patienceSeconds));
        try
        {
            using var response = await click(order, patience.Token);
            status = (int)response.StatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException) { }   // status 0: left or refused
        _visits.Add(new Visit(page, second, status, Stopwatch.GetElapsedTime(started).TotalMilliseconds, order));
    }

    /// <summary>Customers who got a good answer in this period, whenever they clicked.</summary>
    public int AnsweredWell(double from, double to) => _visits.Count(v => v.Ok && v.Second + v.Milliseconds / 1000 is var end && end >= from && end < to);

    public int Clicked(double from, double to) => _clicks.Count(second => second >= from && second < to);

    public Summary Summarize(string page, double from, double to) =>
        new([.. _visits.Where(v => v.Page == page && v.Second >= from && v.Second < to)]);
}

public sealed class Summary(Visit[] visits)
{
    private readonly double[] _sorted = [.. visits.Select(v => v.Milliseconds).Order()];

    public int Count => visits.Length;
    public double OkPercent => visits.Length == 0 ? 0 : 100.0 * visits.Count(v => v.Ok) / visits.Length;
    public double PaidPercent => visits.Length == 0 ? 0 : 100.0 * visits.Count(v => v.Status is 200 or 201) / visits.Length;
    public double WithinPercent(double ms) => visits.Length == 0 ? 0 : 100.0 * visits.Count(v => v.Ok && v.Milliseconds <= ms) / visits.Length;
    public double Percentile(double p) => _sorted.Length == 0 ? 0 : _sorted[(int)Math.Min(_sorted.Length - 1, _sorted.Length * p)];
}
