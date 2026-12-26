using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using OpenFga.Sdk.Client;
using OpenFga.Sdk.Client.Model;
using ShopFlow.Access;

// Talks to Ordering (5271), Staff (5272) and OpenFGA (21780). Orders 5, 10, 15 … leave from Hanoi, 8, 13 … from Saigon.
const string Ordering = "http://localhost:5271", Staff = "http://localhost:5272", OpenFga = "http://127.0.0.1:21780";
const string Database = "Host=localhost;Port=21732;Database=ordering;Username=postgres;Password=postgres";
using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };

switch (args)
{
    case ["publish"]: return await PublishAsync();
    case ["who"]: await WhoAsync(); break;
    case ["revoke"]: await RevokeAsync(30); break;
    case ["revoke", var seconds]: await RevokeAsync(int.Parse(seconds)); break;
    case ["byhand"]: await ByHandAsync(); break;
    case ["watch"]: await WatchAsync(); break;
    case ["price"]: await PriceAsync(); break;
    default: Console.WriteLine("publish | who | revoke [seconds] | byhand | watch | price"); return 1;
}
return 0;

// What a pipeline does when model.fga changes: run its tests, and only then add a version.
async Task<int> PublishAsync()
{
    var (code, output) = await FgaAsync("model", "test", "--tests", "/model/model.tests.fga.yaml");
    Console.WriteLine(output.Trim());
    if (code != 0) { Console.WriteLine("Not published: the model does not do what its tests say."); return 1; }
    using var client = await Stores.PublishAsync(http, OpenFga, "shopflow", await ModelAsync());
    Console.WriteLine($"Published. Store {client.StoreId}, model {client.AuthorizationModelId}. Running services keep the old model until they start again.");
    return 0;
}

async Task WhoAsync()
{
    const long hanoi = 10, saigon = 13;
    var dealer = await DealerOrderAsync();
    Console.WriteLine($"{"",-10}{"Hanoi " + hanoi,-22}{"Saigon " + saigon,-22}{"Thanh Cong " + dealer,-22}newest orders");
    foreach (var user in new[] { "quan", "phuong", "ha", "minh", "son", "thu", "dai", "stranger" })
    {
        var cells = new List<string>();
        foreach (var id in new[] { hanoi, saigon, dealer })
            cells.Add($"see {await SendAsync(HttpMethod.Get, $"{Ordering}/orders/{id}", user)}, cancel {await SendAsync(HttpMethod.Post, $"{Ordering}/orders/{id}/cancel", user)}");
        var page = await GetAsync<JsonElement[]>($"{Ordering}/orders?take=100", user);
        var places = page?.GroupBy(o => o.GetProperty("warehouse").GetString()!["warehouse:".Length..]).OrderBy(g => g.Key).Select(g => $"{g.Key} {g.Count()}");
        Console.WriteLine($"{user,-10}{cells[0],-22}{cells[1],-22}{cells[2],-22}{(places is null ? "no answer" : string.Join(", ", places) is { Length: > 0 } text ? text : "none")}");
    }
}

// Ha loses the job as manager of Hanoi. For how long do the old permissions still work?
async Task RevokeAsync(int patience)
{
    const string job = "person=ha&job=manager&place=warehouse:hanoi";
    // A remembered "no" lives on as well: after the last drill it takes a moment until ha is back.
    for (var i = 0; i < 150 && (await SeeAsync() is not 200 || await ListAsync() is 0); i++) await Task.Delay(100);
    var before = (see: await SeeAsync(), list: await ListAsync());
    Console.WriteLine($"before: see an order {before.see}, Hanoi orders in the list: {before.list}");
    var watch = Stopwatch.StartNew();
    Console.WriteLine($"quan takes the job away from ha: {await SendAsync(HttpMethod.Delete, $"{Staff}/assignments?{job}", "quan")} after {watch.ElapsedMilliseconds} ms");
    try
    {
        await Task.WhenAll(
            GoneAsync("cancel an order", async () => await SendAsync(HttpMethod.Post, $"{Ordering}/orders/99990/cancel", "ha") is not 204),
            GoneAsync("see an order", async () => await SeeAsync() is not 200),
            GoneAsync("see the list", async () => await ListAsync() is 0));
    }
    finally
    {
        var back = await http.SendAsync(As("quan", new(HttpMethod.Post, $"{Staff}/assignments") { Content = JsonContent.Create(new { person = "ha", job = "manager", place = "warehouse:hanoi" }) }));
        Console.WriteLine($"ha gets the job back: {(int)back.StatusCode}");
    }

    async Task<int> SeeAsync() => await SendAsync(HttpMethod.Get, $"{Ordering}/orders/99995", "ha");
    async Task<int> ListAsync() => (await GetAsync<JsonElement[]>($"{Ordering}/orders?take=50", "ha"))?.Length ?? -1;
    async Task GoneAsync(string what, Func<Task<bool>> gone)
    {
        while (watch.Elapsed.TotalSeconds < patience)
        {
            if (await gone()) { Console.WriteLine($"ha can no longer {what,-16} after {watch.Elapsed.TotalSeconds,6:F2} s"); return; }
            await Task.Delay(20);
        }
        Console.WriteLine($"ha can STILL {what,-22} after {watch.Elapsed.TotalSeconds,6:F2} s");
    }
}

// Somebody helps a friend with one request to OpenFGA, past Staff.
async Task ByHandAsync()
{
    using var client = await Stores.OpenAsync(http, OpenFga, "shopflow");
    var fact = new Fact("user:friend", "director", "region:vietnam");
    await client.Write(new ClientWriteRequest { Writes = [Tuples.From(fact)] }, new ClientWriteOptions { Conflict = new ConflictOptions { OnDuplicateWrites = OnDuplicateWrites.Ignore } });
    Console.WriteLine($"a tuple written by hand. friend sees order 13: {await SendAsync(HttpMethod.Get, $"{Ordering}/orders/13", "friend")}");
    var answer = await http.SendAsync(As("quan", new(HttpMethod.Post, $"{Staff}/sync/reconcile")));
    Console.WriteLine($"reconcile: {await answer.Content.ReadAsStringAsync()}");
    Console.WriteLine($"friend cancels order 13: {await SendAsync(HttpMethod.Post, $"{Ordering}/orders/13/cancel", "friend")}");
}

// Prints a line whenever an answer changes. Stop OpenFGA meanwhile.
async Task WatchAsync()
{
    Console.WriteLine("ha: order 5 again and again, a new order each time, the list. minh: tries to cancel (never allowed). Ctrl+C ends it.");
    var (watch, last, other) = (Stopwatch.StartNew(), "", 1000);
    while (true)
    {
        var line = $"known order {await SendAsync(HttpMethod.Get, $"{Ordering}/orders/5", "ha")}, new order {await SendAsync(HttpMethod.Get, $"{Ordering}/orders/{other += 5}", "ha")}"
            + $", list {await SendAsync(HttpMethod.Get, $"{Ordering}/orders", "ha")}, cancel {await SendAsync(HttpMethod.Post, $"{Ordering}/orders/5/cancel", "minh")}";
        if (line != last) Console.WriteLine($"{watch.Elapsed.TotalSeconds,6:F1} s  {last = line}");
        await Task.Delay(200);
    }
}

// Three ways to get "the newest 20 orders that I may see", and what one check costs. In its own store, which is deleted at the end.
async Task PriceAsync()
{
    await using var database = NpgsqlDataSource.Create(Database);
    using var slow = new HttpClient();
    using var client = await Stores.PublishAsync(slow, OpenFga, "shopflow-price", await ModelAsync());
    try
    {
        await client.Write(new ClientWriteRequest { Writes = [Tuples.From(new("user:ha", "manager", "warehouse:hanoi")), Tuples.From(new("user:dai", "member", "dealer:thanhcong"))] });
        var facts = await OrderFactsAsync(database, long.MaxValue, 1_000_000);
        var copying = Stopwatch.StartNew();
        await Parallel.ForEachAsync(facts.SelectMany(f => f.Value).Chunk(100), new ParallelOptions { MaxDegreeOfParallelism = 16 },
            async (some, ct) => await client.Write(new ClientWriteRequest { Writes = [.. some.Select(Tuples.From)] }, cancellationToken: ct));
        Console.WriteLine($"copying {facts.Count:N0} orders to OpenFGA: {copying.Elapsed.TotalSeconds:F1} s");

        foreach (var (user, share) in new[] { ("user:ha", "1 order in 5"), ("user:dai", "1 order in 451") })
        {
            var right = await PlacesFirstAsync(user);
            Console.WriteLine($"\n{user} may see {share}");
            await TimeAsync("page, then check each ", user, right, () => CheckEachAsync(user));
            await TimeAsync("list the orders, then page", user, right, () => ListOrdersAsync(user));
            await TimeAsync("list the places, then page", user, right, () => PlacesFirstAsync(user));
        }

        using var services = new Factory(slow);
        var options = Options.Create(new AccessOptions { ApiUrl = OpenFga, Store = "shopflow-price" });
        var access = new AccessClient(services, TimeProvider.System, options);
        using var decisions = new Decisions(access, TimeProvider.System, options, NullLogger<Decisions>.Instance);
        Console.WriteLine();
        foreach (var round in new[] { "warm up", "1", "2", "3" })
        {
            await ManyAsync(round, "check, asked every time", id => decisions.CanAsync("user:ha", "can_view", $"order:{id}", Freshness.Now, default, new Fact("warehouse:hanoi", "warehouse", $"order:{id}")));
            await ManyAsync(round, "check, answer known", id => decisions.CanAsync("user:ha", "can_view", $"order:{id}", Freshness.Recent, default, new Fact("warehouse:hanoi", "warehouse", $"order:{id}")));
        }
    }
    finally { await client.DeleteStore(); }

    async Task<List<long>> CheckEachAsync(string user)
    {
        var (found, before) = (new List<long>(), long.MaxValue);
        while (found.Count < 20 && await OrderFactsAsync(database, before, 50) is { Count: > 0 } page)
        {
            var answers = await client.BatchCheck(new ClientBatchCheckRequest
            {
                Checks = [.. page.Select(o => new ClientBatchCheckItem { User = user, Relation = "can_view", Object = $"order:{o.Key}", CorrelationId = o.Key.ToString(), Context = new { now = DateTime.UtcNow } })],
            });
            found.AddRange(answers.Result.Where(a => a.Allowed).Select(a => long.Parse(a.CorrelationId)).OrderDescending());
            before = page.Keys.Min();
        }
        return [.. found.Take(20)];
    }

    async Task<List<long>> ListOrdersAsync(string user)
    {
        var ids = (await client.ListObjects(new ClientListObjectsRequest { User = user, Relation = "can_view", Type = "order", Context = new { now = DateTime.UtcNow } })).Objects.Select(o => long.Parse(o["order:".Length..])).ToArray();
        return await IdsAsync("select id from orders where id = any($1) order by id desc limit 20", ids);
    }

    async Task<List<long>> PlacesFirstAsync(string user)
    {
        var lists = await Task.WhenAll(new[] { "warehouse", "dealer" }.Select(type => client.ListObjects(new ClientListObjectsRequest { User = user, Relation = "can_view_orders", Type = type, Context = new { now = DateTime.UtcNow } })));
        return await IdsAsync("select id from orders where warehouse = any($1) or dealer = any($2) order by id desc limit 20", lists[0].Objects.ToArray(), lists[1].Objects.ToArray());
    }

    async Task<List<long>> IdsAsync(string sql, params object[] values)
    {
        await using var command = database.CreateCommand(sql);
        foreach (var value in values) command.Parameters.AddWithValue(value);
        await using var reader = await command.ExecuteReaderAsync();
        var ids = new List<long>();
        while (await reader.ReadAsync()) ids.Add(reader.GetInt64(0));
        return ids;
    }

    static async Task TimeAsync(string name, string user, List<long> right, Func<Task<List<long>>> way)
    {
        var (times, result) = (new List<double>(), new List<long>());
        await way();
        for (var i = 0; i < 5; i++) { var watch = Stopwatch.StartNew(); result = await way(); times.Add(watch.Elapsed.TotalMilliseconds); }
        times.Sort();
        Console.WriteLine($"  {name,-27} {times[2],8:F1} ms (median of 5)   {result.Intersect(right).Count()} of the {right.Count} right orders");
    }

    static async Task ManyAsync(string round, string name, Func<int, Task<bool>> ask)
    {
        const int calls = 2000;
        var (times, total) = (new double[calls], Stopwatch.StartNew());
        await Parallel.ForAsync(0, calls, new ParallelOptions { MaxDegreeOfParallelism = 20 }, async (i, _) =>
        {
            var one = Stopwatch.StartNew();
            if (!await ask(i % 100)) throw new InvalidOperationException("ha must be allowed");
            times[i] = one.Elapsed.TotalMilliseconds;
        });
        var seconds = total.Elapsed.TotalSeconds;
        Array.Sort(times);
        if (round != "warm up") Console.WriteLine($"{name,-24} p50 {times[calls / 2],7:F3} ms   p95 {times[calls * 95 / 100],7:F3} ms   {calls / seconds,9:F0}/s");
    }
}

static async Task<SortedDictionary<long, Fact[]>> OrderFactsAsync(NpgsqlDataSource database, long before, int take)
{
    await using var command = database.CreateCommand("select id, warehouse, dealer from orders where id < $1 order by id desc limit $2");
    command.Parameters.AddWithValue(before);
    command.Parameters.AddWithValue(take);
    await using var reader = await command.ExecuteReaderAsync();
    var orders = new SortedDictionary<long, Fact[]>();
    while (await reader.ReadAsync())
    {
        var (id, warehouse) = (reader.GetInt64(0), new Fact(reader.GetString(1), "warehouse", $"order:{reader.GetInt64(0)}"));
        orders[id] = reader.IsDBNull(2) ? [warehouse] : [warehouse, new(reader.GetString(2), "dealer", $"order:{id}")];
    }
    return orders;
}

static async Task<long> DealerOrderAsync()
{
    await using var database = NpgsqlDataSource.Create(Database);
    await using var command = database.CreateCommand("select id from orders where dealer = 'dealer:thanhcong' and warehouse = 'warehouse:saigon' order by id limit 1");
    return (long)(await command.ExecuteScalarAsync())!;
}

async Task<int> SendAsync(HttpMethod method, string url, string user) => (int)(await http.SendAsync(As(user, new(method, url)))).StatusCode;

async Task<T?> GetAsync<T>(string url, string user)
{
    using var response = await http.SendAsync(As(user, new(HttpMethod.Get, url)));
    return response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<T>() : default;
}

static HttpRequestMessage As(string user, HttpRequestMessage request)
{
    request.Headers.Add("X-User", user);
    return request;
}

// OpenFGA accepts models as JSON only. The command line tool translates the readable form, and runs its tests.
static async Task<string> ModelAsync() => await FgaAsync("model", "transform", "--file", "/model/model.fga") is (0, var json) ? json : throw new InvalidOperationException("model.fga is not valid");

static async Task<(int Code, string Output)> FgaAsync(params string[] arguments)
{
    var folder = new DirectoryInfo(Environment.CurrentDirectory);
    while (!File.Exists(Path.Combine(folder.FullName, "openfga", "model.fga"))) folder = folder.Parent ?? throw new InvalidOperationException("Run this inside start/ or solution/");
    var info = new ProcessStartInfo("docker") { RedirectStandardOutput = true, RedirectStandardError = true };
    foreach (var a in (string[])["run", "--rm", "-v", $"{Path.Combine(folder.FullName, "openfga")}:/model:ro", "openfga/cli:v0.9.0", .. arguments]) info.ArgumentList.Add(a);
    using var process = Process.Start(info)!;
    var (output, error) = (process.StandardOutput.ReadToEndAsync(), process.StandardError.ReadToEndAsync());
    await process.WaitForExitAsync();
    return (process.ExitCode, await output is { Length: > 0 } text ? text : await error);
}

sealed class Factory(HttpClient http) : IHttpClientFactory, IDisposable
{
    public HttpClient CreateClient(string name) => http;
    public void Dispose() { }
}
