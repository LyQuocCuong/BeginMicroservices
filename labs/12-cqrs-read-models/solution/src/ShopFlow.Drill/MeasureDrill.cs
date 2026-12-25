using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using ShopFlow.ReadModels;

namespace ShopFlow.Drill;

/// <summary>Asks both ways for the same pages: composed from five services, and from the read model.</summary>
public sealed class MeasureDrill(string shop, string history)
{
    private readonly HttpClient _http = new(new SocketsHttpHandler { MaxConnectionsPerServer = 50 }) { Timeout = TimeSpan.FromMinutes(1) };

    public async Task RunAsync()
    {
        var customers = Enumerable.Range(1, 500).Select(n => $"C-{n:D5}").ToArray();
        string Any(int i) => customers[i * 7 % customers.Length];
        const string filter = "paymentMethod=card&carrier=GHN&take=20";

        // Everything once: compilation, connections, caches.
        await GetAsync($"{shop}/composed/customers/C-00001/orders?mode=naive&take=2");
        await Task.WhenAll(Enumerable.Range(0, 50).Select(i => GetAsync($"{shop}/composed/customers/{Any(i)}/orders")));
        await Task.WhenAll(Enumerable.Range(0, 200).Select(i => GetAsync($"{history}/customers/{Any(i)}/orders")));
        await Task.WhenAll(Enumerable.Range(0, 50).Select(_ => GetAsync($"{history}/orders?{filter}")));
        await Task.WhenAll(Enumerable.Range(0, 50).Select(i => GetAsync($"{history}/support/search?q=0900000{i:D3}")));

        Console.WriteLine($"{"",-46}{"calls",6}{"rows",8}{"p50 ms",10}{"p95 ms",10}{"max ms",10}{"n",6}");
        Console.WriteLine("History page, 20 orders of the biggest customer");
        await SeriesAsync("  composed, one call after the other (N+1)", 40, 10, _ => $"{shop}/composed/customers/C-00001/orders?mode=naive");
        await SeriesAsync("  composed, batched and parallel", 300, 10, _ => $"{shop}/composed/customers/C-00001/orders?mode=batched");
        await SeriesAsync("  read model", 1000, 10, _ => $"{history}/customers/C-00001/orders");
        Console.WriteLine("Support grid: card + GHN, newest shipment first, with the total");
        await SeriesAsync("  composed", 20, 1, _ => $"{shop}/composed/orders?{filter}");
        await SeriesAsync("  read model", 1000, 10, _ => $"{history}/orders?{filter}");
        Console.WriteLine("Support search (Elasticsearch)");
        await SeriesAsync("  by phone", 1000, 10, i => $"{history}/support/search?q=09000{i % 2000 + 1:D5}");
        await SeriesAsync("  by name", 1000, 10, i => $"{history}/support/search?q={Uri.EscapeDataString(SampleOrders.Customer(i % 900 + 1).Person.Name)}");
        await FreshnessAsync();
    }

    /// <summary>A customer places an order and opens the history page at once.</summary>
    private async Task FreshnessAsync()
    {
        const int orders = 100;
        var (missing, late) = (0, 0);
        List<double> waits = [];
        for (var i = 0; i < orders; i++)
        {
            var customer = $"C-{1000 + i:D5}";
            var placed = await PlaceAsync(customer);
            var clock = Stopwatch.StartNew();
            var page = await _http.GetStringAsync($"{history}/customers/{customer}/orders");
            if (!page.Contains(placed.Id, StringComparison.Ordinal)) missing++;
            var waited = await _http.GetFromJsonAsync<JsonElement>($"{history}/customers/{customer}/orders?orderId={placed.Id}&version={placed.Version}");
            waits.Add(clock.Elapsed.TotalMilliseconds);
            if (!waited.GetProperty("upToDate").GetBoolean() || !waited.GetRawText().Contains(placed.Id, StringComparison.Ordinal)) late++;
        }
        waits.Sort();
        Console.WriteLine($"New order, history page opened at once ({orders} times)");
        Console.WriteLine($"  without token: the order was missing {missing} times");
        Console.WriteLine($"  with orderId + version: missing {late} times; visible after p50 {At(waits, 0.5):F0} ms, p95 {At(waits, 0.95):F0} ms, max {waits[^1]:F0} ms");
    }

    private async Task<(string Id, int Version)> PlaceAsync(string customer)
    {
        using var response = await _http.PostAsJsonAsync($"{shop}/orders", new { customerId = customer, sku = "SKU-0001", quantity = 1 });
        response.EnsureSuccessStatusCode();
        var order = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (order.GetProperty("orderId").GetString()!, order.GetProperty("version").GetInt32());
    }

    private async Task SeriesAsync(string name, int count, int parallel, Func<int, string> url)
    {
        var times = new double[count];
        await Parallel.ForEachAsync(Enumerable.Range(0, count), new ParallelOptions { MaxDegreeOfParallelism = parallel }, async (i, _) =>
        {
            var started = Stopwatch.GetTimestamp();
            await GetAsync(url(i));
            times[i] = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        });
        Array.Sort(times);
        var answer = await _http.GetFromJsonAsync<JsonElement>(url(0));
        var list = answer.ValueKind == JsonValueKind.Array ? answer : answer.GetProperty("orders");
        var (calls, rows) = answer.ValueKind == JsonValueKind.Object && answer.TryGetProperty("calls", out var n) ? (n.GetInt32(), answer.GetProperty("rows").GetInt32()) : (1, list.GetArrayLength());
        Console.WriteLine($"{name,-46}{calls,6}{rows,8:N0}{At(times, 0.5),10:F1}{At(times, 0.95),10:F1}{times[^1],10:F1}{count,6}");
    }

    private async Task GetAsync(string url)
    {
        using var response = await _http.GetAsync(url);
        response.EnsureSuccessStatusCode();
        await response.Content.ReadAsByteArrayAsync();
    }

    private static double At(IReadOnlyList<double> sorted, double part) => sorted[Math.Min(sorted.Count - 1, (int)Math.Ceiling(sorted.Count * part) - 1)];
}
