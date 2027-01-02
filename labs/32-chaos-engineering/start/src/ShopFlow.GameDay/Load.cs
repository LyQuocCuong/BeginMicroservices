using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Http.Json;

namespace ShopFlow.GameDay;

/// <summary>Customers who come when they want, and do not wait for each other (Lab 22). A slow shop does not get fewer of them.</summary>
public sealed class Load(Uri shop, int perSecond) : IDisposable
{
    private static readonly TimeSpan GivesUp = TimeSpan.FromSeconds(5);
    private readonly HttpClient http = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromSeconds(5) }) { BaseAddress = shop, Timeout = GivesUp };
    private readonly ConcurrentQueue<Customer> customers = new();
    private readonly Stopwatch clock = new();

    public double Now => clock.Elapsed.TotalSeconds;
    public Customer[] Customers => [.. customers];
    public ConcurrentDictionary<string, int> Answers { get; } = new();

    public async Task RunAsync(CancellationToken stop)
    {
        clock.Start();
        var open = new ConcurrentDictionary<Task, bool>();
        for (var n = 0; !stop.IsCancellationRequested; n++)
        {
            var wait = TimeSpan.FromSeconds((double)n / perSecond) - clock.Elapsed;
            if (wait > TimeSpan.Zero) await Task.Delay(wait, CancellationToken.None);
            var customer = BuyAsync(n);
            open[customer] = true;
            _ = customer.ContinueWith(t => open.TryRemove(t, out _), TaskScheduler.Default);
        }
        await Task.WhenAll(open.Keys);
    }

    private async Task BuyAsync(int n)
    {
        var at = Now;
        bool accepted; string answer;
        try
        {
            using var response = await http.PostAsJsonAsync("/orders", new { customer = $"c{n}", product = $"p{1 + n % 20}", card = "tok_4242" });
            (accepted, answer) = (response.IsSuccessStatusCode, $"{(int)response.StatusCode}");
        }
        catch (Exception problem) when (problem is HttpRequestException or OperationCanceledException)
        {
            (accepted, answer) = (false, problem is HttpRequestException ? "no connection" : "no answer in 5 s");
        }
        customers.Enqueue(new(at, accepted, (Now - at) * 1000));
        Answers.AddOrUpdate(answer, 1, (_, k) => k + 1);
    }

    public void Dispose() => http.Dispose();
}
