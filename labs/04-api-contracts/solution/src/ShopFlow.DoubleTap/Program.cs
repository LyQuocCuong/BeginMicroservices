using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using Npgsql;

// Plays the impatient customer against a running API. measure.ps1 starts the API in every mode and calls this tool.
//   tap     two identical requests per order, some milliseconds apart: how many orders exist twice?
//   latency what does an Idempotency-Key cost?
//   crash   one request the API dies on / the retry after the restart
//   pages   page numbers or a cursor, deep into a long list
var url = Option("--url") ?? "http://localhost:5140";
var run = $"run-{Guid.NewGuid():N}";
using var http = new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { BaseAddress = new Uri(url) };

switch (args.FirstOrDefault())
{
    case "tap": await TapAsync(int.Parse(Option("--pairs") ?? "500"), int.Parse(Option("--customers") ?? "20")); break;
    case "latency": await LatencyAsync(int.Parse(Option("--requests") ?? "2000")); break;
    case "crash": await CrashAsync(Option("--key")!, Option("--customer")!); break;
    case "pages": await PagesAsync(int.Parse(Option("--rows") ?? "200000")); break;
    default: Console.WriteLine("tap | latency | crash | pages"); return 1;
}
return 0;

async Task TapAsync(int pairs, int customers)
{
    await Task.WhenAll(Enumerable.Range(0, customers * 2).Select(_ => PostAsync("/v2/orders", "warm-up", Guid.NewGuid().ToString())));
    foreach (var gap in new[] { 0, 20, 100 })
    {
        int twice = 0, replayed = 0, conflict = 0, failed = 0, next = 0;
        var gaps = new List<double>();
        await Task.WhenAll(Enumerable.Range(0, customers).Select(_ => Task.Run(async () =>
        {
            while (Interlocked.Increment(ref next) <= pairs)
            {
                var key = Guid.NewGuid().ToString();
                var started = Stopwatch.GetTimestamp();
                var first = PostAsync("/v2/orders", run, key);
                if (gap > 0) await Task.Delay(gap);
                var actual = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                var answers = await Task.WhenAll(first, PostAsync("/v2/orders", run, key));
                lock (gaps) gaps.Add(actual);
                if (answers.Where(a => a.Id is not null).Select(a => a.Id).Distinct().Count() > 1) Interlocked.Increment(ref twice);
                if (answers.Any(a => a.Replayed)) Interlocked.Increment(ref replayed);
                if (answers.Any(a => a.Status == 409)) Interlocked.Increment(ref conflict);
                if (answers.Any(a => a.Status is not (201 or 409))) Interlocked.Increment(ref failed);
            }
        })));
        Console.WriteLine($"  second tap after {gap,3} ms (median {Percentile(gaps, 50),5:0.0}): ordered twice {twice,4} of {pairs} = {100.0 * twice / pairs,5:0.0} %   replayed {replayed,4}   409 {conflict,3}   other errors {failed}");
    }
}

async Task LatencyAsync(int requests)
{
    for (var round = 0; round < 2; round++)   // the first round only warms up
        foreach (var withKey in new[] { false, true })
        {
            var times = new List<double>();
            var next = 0;
            await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => Task.Run(async () =>
            {
                while (Interlocked.Increment(ref next) <= requests)
                {
                    var started = Stopwatch.GetTimestamp();
                    var answer = await PostAsync("/v1/orders", run, withKey ? Guid.NewGuid().ToString() : null);
                    var ms = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                    if (answer.Status != 201) throw new InvalidOperationException($"HTTP {answer.Status}");
                    lock (times) times.Add(ms);
                }
            })));
            if (round == 1) Console.WriteLine($"  {(withKey ? "with a key   " : "without a key")} p50 {Percentile(times, 50),6:0.0} ms   p99 {Percentile(times, 99),6:0.0} ms   ({requests} requests, 16 at a time)");
        }
}

async Task CrashAsync(string key, string customer)
{
    try { Console.WriteLine($"  answer: HTTP {(await PostAsync("/v2/orders", customer, key)).Status}"); }
    catch (HttpRequestException) { Console.WriteLine("  answer: none, the connection broke"); }
    await using var db = await OpenAsync();
    await using var count = new NpgsqlCommand("SELECT count(*) FROM orders WHERE customer_id = $1", db) { Parameters = { new() { Value = customer } } };
    Console.WriteLine($"  orders in the database: {await count.ExecuteScalarAsync()}");
}

async Task PagesAsync(int rows)
{
    await using (var db = await OpenAsync())
    {
        await using var seed = new NpgsqlCommand($"""
            INSERT INTO orders (id, customer_id, sku, quantity, total_amount, currency, status, created_at)
            SELECT gen_random_uuid(), '{run}', 'SKU-3', 1, 89000, 'VND', 'Placed', now() - n * interval '1 minute' FROM generate_series(1, {rows}) n;
            ANALYZE orders;
            """, db) { CommandTimeout = 120 };
        await seed.ExecuteNonQueryAsync();
    }

    const int size = 100;
    string? cursor = null;
    for (var page = 1; page <= rows / size; page++)
    {
        var v2 = $"/v2/orders?limit={size}" + (cursor is null ? "" : $"&cursor={cursor}");
        if (page == 1 || page == rows / size / 10 || page == rows / size)
            Console.WriteLine($"  page {page,5}: page number (v1) {await MedianAsync($"/v1/orders?page={page}&size={size}"),6:0.0} ms   cursor (v2) {await MedianAsync(v2),6:0.0} ms");
        cursor = (await GetAsync(v2)).GetProperty("nextCursor").GetString();
    }

    async Task<double> MedianAsync(string path)
    {
        var times = new List<double>();
        for (var i = 0; i < 31; i++)
        {
            var started = Stopwatch.GetTimestamp();
            await GetAsync(path);
            times.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
        return Percentile(times, 50);
    }
}

async Task<JsonElement> GetAsync(string path)
{
    using var request = new HttpRequestMessage(HttpMethod.Get, path) { Headers = { { "X-Customer-Id", run } } };
    using var response = await http.SendAsync(request);
    response.EnsureSuccessStatusCode();
    return await response.Content.ReadFromJsonAsync<JsonElement>();
}

async Task<Answer> PostAsync(string path, string customer, string? key)
{
    using var request = new HttpRequestMessage(HttpMethod.Post, path) { Headers = { { "X-Customer-Id", customer } }, Content = JsonContent.Create(new { sku = "SKU-1", quantity = 1 }) };
    if (key is not null) request.Headers.Add("Idempotency-Key", key);
    using var response = await http.SendAsync(request);
    var id = (int)response.StatusCode == 201 ? (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString() : null;
    return new Answer((int)response.StatusCode, id, response.Headers.Contains("Idempotent-Replayed"));
}

async Task<NpgsqlConnection> OpenAsync()
{
    var db = new NpgsqlConnection(Environment.GetEnvironmentVariable("LAB04_DB") ?? "Host=localhost;Port=20400;Database=ordering;Username=shopflow;Password=shopflow_dev");
    await db.OpenAsync();
    return db;
}

static double Percentile(List<double> values, int p)
{
    var sorted = values.Order().ToList();
    return sorted[Math.Min(sorted.Count - 1, sorted.Count * p / 100)];
}

string? Option(string name) => Array.IndexOf(args, name) is >= 0 and var i && i + 1 < args.Length ? args[i + 1] : null;

internal sealed record Answer(int Status, string? Id, bool Replayed);
