using System.Diagnostics;
using ShopFlow.Drill;

try
{
    switch (args.FirstOrDefault())
    {
        case "run": await RunAsync(Number(1, 5)); break;
        case "incident": await IncidentAsync(); break;
        case "find" when args.Length > 1: await Finder.FindAsync(args[1]); break;
        case "load": await LoadAsync((int)Number(1, 1000), Number(2, 40)); break;
        case "overhead": await Overhead.MeasureAsync((int)Number(1, 3)); break;
        case "cardinality": await Cardinality.MeasureAsync((int)Number(1, 20_000)); break;
        default:
            Console.WriteLine("""
                run [orders per second]           the shop with steady traffic, until Ctrl+C; look at http://localhost:22000
                incident                          the ticket: an order is stuck, and every service says "I am fine"
                find <order id>                   everything the three stores know about one order
                load [orders] [per second]        how much telemetry is made, and how much of it is kept
                overhead [rounds]                 what telemetry costs the service
                cardinality [customers]           what a customer id as a metric tag costs
                """);
            break;
    }
}
catch (Exception e) when (e is InvalidOperationException or HttpRequestException) { Console.WriteLine($"Stopped: {e.Message}"); Environment.ExitCode = 1; }

double Number(int position, double otherwise) =>
    args.Length > position ? double.Parse(args[position], System.Globalization.CultureInfo.InvariantCulture) : otherwise;

static async Task RunAsync(double perSecond)
{
    using var stop = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
    await using var shop = await Shop.OpenAsync();
    Console.WriteLine($"{perSecond} orders per second. Dashboard: http://localhost:22000  Stop with Ctrl+C.");
    while (!stop.IsCancellationRequested)
    {
        var placed = await Shop.TrafficAsync((int)(100 * Math.Ceiling(perSecond / 10)), perSecond, ct: stop.Token);
        if (placed.Count > 0) Console.WriteLine($"  {DateTime.Now:HH:mm:ss}  for example {string.Join(", ", placed.DistinctBy(o => o.Method).Select(o => $"{o.Id} ({o.Method})"))}");
    }
}

static async Task IncidentAsync()
{
    await using var shop = await Shop.OpenAsync("--Payment:SkipUnknownAnswers=true", "--Orders:WaitingTooLong=00:00:10");
    Console.WriteLine("Orders are coming in, 5 per second ...");
    var placed = await Shop.TrafficAsync(100, 5);
    await Task.Delay(TimeSpan.FromSeconds(12));

    var stuck = placed.First(o => o.Method == "wallet").Id;
    Console.WriteLine($"\nA customer calls: \"Order {stuck}, what is going on?\"  Its status: {await Shop.StatusAsync(stuck)}\n");
    Console.WriteLine("What the teams see on their own dashboards (HTTP 5xx of the last 5 minutes):");
    foreach (var service in new[] { "ordering", "inventory", "payment" })
        Console.WriteLine($"  {service,-10} {await Backends.MetricAsync($"sum(increase(http_server_request_duration_seconds_count{{service_name=\"{service}\",http_response_status_code=~\"5..\"}}[5m]))") ?? 0:0} errors: \"we are fine\"");
    Console.WriteLine($"What the business metric says: {(await Backends.MetricAsync("max(last_over_time(shopflow_orders_waiting[15s]))"))?.ToString() ?? "? (no such metric)"} orders are waiting too long\n");

    var clock = Stopwatch.StartNew();
    await Finder.FindAsync(stuck);
    Console.WriteLine($"\nAsked and answered in {clock.ElapsedMilliseconds} ms. Now find the same in Grafana: http://localhost:22000");
}

static async Task LoadAsync(int orders, double perSecond)
{
    await using var shop = await Shop.OpenAsync();
    await Shop.TrafficAsync(20, 20);
    await Task.Delay(TimeSpan.FromSeconds(20));                 // SDK 5 s, decision 10 s, queue 1 s: the warm-up is through
    var before = await CountAsync();
    var clock = Stopwatch.StartNew();
    var placed = await Shop.TrafficAsync(orders, perSecond, giftCards: true);
    var took = clock.Elapsed;
    await Task.Delay(TimeSpan.FromSeconds(30));                 // and until the very last order can be found, too
    var after = await CountAsync();
    Console.WriteLine($"{placed.Count} orders in {took.TotalSeconds:0} s");
    foreach (var ((name, was), (_, now)) in before.Zip(after)) Console.WriteLine($"  {name,-34} {now - was,10:#,0}   {(now - was) / placed.Count,8:0.0} per order");
    foreach (var kind in placed.GroupBy(o => o.Method == "gift-card" ? "failed (gift card)" : "healthy").OrderBy(g => g.Key))
    {
        var sample = kind.Take(100).ToList();
        var kept = (await Task.WhenAll(sample.Select(o => Backends.TracesAsync($"{{ span.order.id = \"{o.Id}\" }}")))).Count(t => t.Count > 0);
        Console.WriteLine($"  orders with a trace, {kind.Key,-20} {kept} of {sample.Count}");
    }

    static async Task<List<(string, double)>> CountAsync() =>
    [
        ("spans to the Collector", await Backends.CollectorAsync("otelcol_receiver_accepted_spans")),
        ("spans kept in Tempo", await Backends.CollectorAsync("otelcol_exporter_sent_spans")),
        ("log lines to Loki", await Backends.CollectorAsync("otelcol_exporter_sent_log_records")),
        ("metric points to Prometheus", await Backends.CollectorAsync("otelcol_exporter_sent_metric_points")),
    ];
}
