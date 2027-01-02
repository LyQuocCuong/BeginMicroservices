using System.Collections.Concurrent;
using System.Diagnostics;
using ShopFlow.Load;

// dotnet run -- <scenario>      look | page | attack deep | attack cheap
using var shop = new Shop(Path.Combine(FindSolution(), "operations"));
const string OrderPage = "web/OrderPage";
return args.FirstOrDefault() switch
{
    "look" => await LookAsync(),
    "page" => await PageAsync(),
    "attack" => await AttackAsync(args.ElementAtOrDefault(1) ?? "deep"),
    _ => Fail("scenario: look | page | attack deep | cheap"),
};

// One page, and what it costs the databases.
async Task<int> LookAsync()
{
    await shop.SendAsync(shop.Trusted(OrderPage, new { orders = 10 }));
    foreach (var (name, request) in new (string, Func<HttpRequestMessage>)[]
    {
        ("order page, BFF", () => Shop.Get(Shop.Bff + "/web/order-page")),
        ("order page, graph", () => shop.Trusted(OrderPage, new { orders = 10 })),
        ("order list, graph", () => shop.Trusted("mobile/OrderList")),
        ("product page, graph", () => shop.Trusted("web/ProductPage", new { id = 7 })),
        ("shelf, graph", () => shop.Trusted("kiosk/Shelf", new { category = "books" })),
    })
    {
        var before = await shop.StatementsAsync();
        var answer = await shop.SendAsync(request());
        var after = await shop.StatementsAsync();
        Console.WriteLine($"{name,-20} {answer.Status} {(answer.Ok ? "ok    " : "errors")} {answer.Body.Length,6} bytes   SQL: catalog {Spent(0)}, ordering {Spent(1)}, inventory {Spent(2)}");
        if (!answer.Ok) Console.WriteLine("  " + answer.Body[..Math.Min(400, answer.Body.Length)]);

        string Spent(int i) => (after[i] - before[i])?.ToString() ?? "down";
    }
    return 0;
}

// The same page from the BFF and from the graph, 200 customers a second each, one after the other, twice.
async Task<int> PageAsync()
{
    await RunAsync(50, 3, i => shop.Trusted(OrderPage, new { orders = 10 }, i));
    await RunAsync(50, 3, i => Shop.Get(Shop.Bff + "/web/order-page", i));
    for (var round = 1; round <= 2; round++)
    {
        Print($"BFF   #{round}", await RunAsync(200, 10, i => Shop.Get(Shop.Bff + "/web/order-page", i % 2000 + 1)));
        Print($"graph #{round}", await RunAsync(200, 10, i => shop.Trusted(OrderPage, new { orders = 10 }, i % 2000 + 1)));
    }
    return 0;
}

// 50 customers a second look at their orders. In the middle somebody sends one small query, once a second, for 10 seconds.
async Task<int> AttackAsync(string kind)
{
    // A new number in each query: the gateway remembers plans, and somebody who wants to hurt it knows that.
    string Query(int number) => kind switch
    {
        // Each level asks for 10 times more: 50, 500, and after five levels 5 million.
        "deep" => "{ products(first: 50) " + string.Concat(Enumerable.Repeat("{ boughtTogether(first: 10) ", 5)) + "{ id }" + string.Concat(Enumerable.Repeat(" }", 6)),
        // Not deep, and so cheap that a limit on cost does not see it. But the gateway has to find one plan for all of it.
        "cheap" => Aliases(14, $"productById(id: {number + 1}) {{ id name available boughtTogether(first: 1) {{ id name available }} }}"),
        _ => throw new ArgumentException("deep | cheap"),
    };
    Console.WriteLine($"{kind}: {Query(0).Length:N0} characters, {Query(0)[..70]}...");
    await RunAsync(50, 3, i => shop.Trusted("mobile/OrderList", null, i));
    var customers = RunAsync(50, 25, i => shop.Trusted("mobile/OrderList", null, i % 2000 + 1));
    await Task.Delay(5000);
    var attack = await RunAsync(1, 10, i => shop.Text(Query(i)));
    await Task.Delay(500);
    var all = await customers;
    Print("before  ", all.Where(x => x.At < 5).ToList());
    Print("attack  ", all.Where(x => x.At is >= 5 and < 15).ToList());
    Print("after   ", all.Where(x => x.At >= 17).ToList());
    Console.WriteLine($"attacker: {string.Join(", ", attack.GroupBy(x => x.Answer.Status).Select(g => $"{g.Count()} x {g.Key}"))}, biggest answer {attack.Max(x => x.Answer.Body.Length) / 1024:N0} KB, slowest {attack.Max(x => x.Answer.Time).TotalMilliseconds:N0} ms");
    var refused = attack.FirstOrDefault(x => !x.Answer.Ok && x.Answer.Body.Length > 0);
    if (refused is not null) Console.WriteLine("  " + refused.Answer.Body[..Math.Min(260, refused.Answer.Body.Length)]);
    Console.WriteLine("memory at its peak: " + string.Join(", ", new[] { "Graph", "Catalog", "Ordering", "Inventory" }.SelectMany(name => Process.GetProcessesByName("ShopFlow." + name)).Select(p => $"{p.ProcessName[9..]} {p.PeakWorkingSet64 / 1024 / 1024:N0} MB")));
    return 0;
}

static string Aliases(int count, string field) => "{ " + string.Join(' ', Enumerable.Range(1, count).Select(i => $"a{i}: {field}")) + " }";

// So many requests a second, whether or not the last ones have come back: real customers do not wait for each other.
async Task<List<Sample>> RunAsync(int perSecond, int seconds, Func<int, HttpRequestMessage> request)
{
    var samples = new ConcurrentBag<Sample>();
    var running = new List<Task>();
    var clock = Stopwatch.StartNew();
    for (var i = 0; i < perSecond * seconds; i++)
    {
        var due = i * 1000.0 / perSecond;
        while (clock.Elapsed.TotalMilliseconds < due) await Task.Delay(1);
        var number = i;
        running.Add(Task.Run(async () => samples.Add(new(due / 1000, await shop.SendAsync(request(number))))));
    }
    await Task.WhenAll(running);
    return [.. samples];
}

static void Print(string name, List<Sample> samples)
{
    var times = samples.Select(x => x.Answer.Time.TotalMilliseconds).Order().ToArray();
    Console.WriteLine($"{name} {samples.Count,5} requests, {samples.Count(x => x.Answer.Ok) * 100.0 / samples.Count,5:N1} % good, p50 {times[times.Length / 2],6:N1} ms, p95 {times[(int)(times.Length * .95)],7:N1} ms, slowest {times[^1],7:N0} ms");
}

static int Fail(string message) { Console.Error.WriteLine(message); return 1; }

static string FindSolution()
{
    var directory = new DirectoryInfo(AppContext.BaseDirectory);
    while (!File.Exists(Path.Combine(directory.FullName, "ShopFlow.Lab34.slnx"))) directory = directory.Parent ?? throw new InvalidOperationException("Run it inside of the lab.");
    return directory.FullName;
}

internal sealed record Sample(double At, Answer Answer);
