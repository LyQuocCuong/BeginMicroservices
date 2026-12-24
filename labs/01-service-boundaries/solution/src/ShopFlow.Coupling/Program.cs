using System.Diagnostics;
using System.Globalization;
using ShopFlow.Coupling;

// coupling --map data/map-by-entity.json [--map …] [--log data/git-log.txt | --git C:\path\to\repo] [--max-files 30]
// calls    [--file data/usecases.json] [--availability 0.999] [--rtt 1]
// chatty   [--checkouts 2000] [--delay 0]
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var data = Path.Combine(AppContext.BaseDirectory, "data");

switch (args.FirstOrDefault())
{
    case "coupling": Coupling(); break;
    case "calls": Calls(); break;
    case "chatty": await ChattyAsync(); break;
    default: Console.WriteLine("Commands: coupling | calls | chatty (see the README)"); break;
}

string[] Options(string name) => [.. args.Zip(args.Skip(1)).Where(p => p.First == name).Select(p => p.Second)];
string Option(string name, string fallback) => Options(name).LastOrDefault() ?? fallback;

void Coupling()
{
    var history = Option("--git", "") is { Length: > 0 } repository
        ? GitLog.ReadRepository(repository)
        : GitLog.Parse(File.ReadLines(Option("--log", Path.Combine(data, "git-log.txt"))));
    var maps = Options("--map");
    if (maps.Length == 0) maps = [.. Directory.GetFiles(data, "map-*.json").Order()];

    foreach (var report in maps.Select(m => CouplingReport.Build(history, ServiceMap.Load(m), int.Parse(Option("--max-files", "30")))))
    {
        Console.WriteLine($"== {report.Map}  ({report.Changes} changes)");
        Console.WriteLine($"   services per change     {report.ServicesPerChange:F2}");
        Console.WriteLine($"   single-service changes  {report.SingleServiceShare:P0}");
        Console.WriteLine($"   largest service is in   {report.LargestServiceShare:P0} of the changes");
        Console.WriteLine("   changes together most often:");
        foreach (var pair in report.CoChanges.Take(5))
            Console.WriteLine($"     {pair.A,-16} {pair.B,-16} {pair.Together,3} x   {pair.Strength,4:P0}");
        Console.WriteLine();
    }
}

void Calls()
{
    var availability = double.Parse(Option("--availability", "0.999"));
    var roundTrip = double.Parse(Option("--rtt", "1"));
    Console.WriteLine($"Assumptions: every service {availability:P2} available, {roundTrip} ms per call, calls in sequence\n");
    foreach (var design in CallCost.Load(Option("--file", Path.Combine(data, "usecases.json"))))
    {
        Console.WriteLine($"== {design.Name}");
        foreach (var c in design.UseCases.Select(u => CallCost.Of(u, availability, roundTrip)))
            Console.WriteLine($"   {c.UseCase,-16} {c.RoundTrips,3} round trips  {c.Services,2} services  {c.Availability:P2} available  {c.NetworkMs,5:F0} ms of network");
    }
}

async Task ChattyAsync()
{
    var checkouts = int.Parse(Option("--checkouts", "2000"));
    var delay = TimeSpan.FromMilliseconds(double.Parse(Option("--delay", "0")));
    var cart = new Cart([new("PHONE", 1), new("CASE", 2), new("CABLE", 1)], "VIP-7", "WELCOME", "HCM");

    await using var service = await PricingService.StartAsync("http://127.0.0.1:5110", DayOfWeek.Friday, delay);
    using var http = new HttpClient { BaseAddress = service.Address };
    Console.WriteLine($"{checkouts} checkouts per design, one after the other; simulated network delay {delay.TotalMilliseconds} ms per call");

    foreach (var (name, pricing) in new (string, ICartPricing)[]
    {
        ("split, 7 calls", new ChattyPricing(http)),
        ("split, 1 call", new CoarsePricing(http)),
        ("merged", new LocalPricing(DayOfWeek.Friday)),
    })
    {
        for (var i = 0; i < Math.Min(300, checkouts); i++) await pricing.QuoteAsync(cart);   // JIT warm-up
        var requestsBefore = service.Requests;
        var samples = new double[checkouts];
        decimal total = 0;
        for (var i = 0; i < checkouts; i++)
        {
            var started = Stopwatch.GetTimestamp();
            total = await pricing.QuoteAsync(cart);
            samples[i] = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        }
        Array.Sort(samples);
        var calls = (service.Requests - requestsBefore) / (double)checkouts;
        Console.WriteLine($"  {name,-16} total {total:N0}  calls/checkout {calls:F0}  p50 {samples[checkouts / 2]:F3} ms  p99 {samples[(int)(checkouts * 0.99)]:F3} ms");
    }
}
