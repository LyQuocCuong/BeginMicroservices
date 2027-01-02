using System.Diagnostics;
using System.Globalization;
using ShopFlow.GameDay;

// dotnet run -- k8s/experiments/2-slow-cache.yaml predictions.txt
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
const int Before = 5, Chaos = 20, After = 15;
var (file, shop) = (args[0], new Uri(Environment.GetEnvironmentVariable("SHOP") ?? "http://127.0.0.1:5420"));
var name = Path.GetFileNameWithoutExtension(file);
var (steady, button) = (new SteadyState(), new StopButton());

if (Predictions.Find(File.ReadAllLines(args[1]), name) is not { } prediction)
{
    Console.WriteLine($"What do you expect? Write it into predictions.txt first:   {name} | holds or breaks | why");
    return 2;
}
Console.WriteLine($"{name}: you say that the shop {(prediction.Holds ? "holds" : "breaks")}, because {prediction.Why}");

var old = await Books.OpenAsync();
using var finish = new CancellationTokenSource();
using var load = new Load(shop, perSecond: 100);
// Without this, Ctrl+C would leave the shop broken. And if the whole laptop dies, "duration" in the file is the last line of defence.
Console.CancelKeyPress += (_, key) => { key.Cancel = true; finish.Cancel(); };
var customers = load.RunAsync(finish.Token);

await Task.Delay(TimeSpan.FromSeconds(3));                                // warm up
var begin = load.Now;
await Task.Delay(TimeSpan.FromSeconds(Before));
var normal = steady.Check(Between(begin, load.Now));
Console.WriteLine($"  before    {normal}");
if (!normal.Holds)
{
    Console.WriteLine("  The shop is not healthy, so nobody breaks anything today. Look for the reason first.");
    await finish.CancelAsync();
    await customers;
    return 3;
}

double broken = load.Now, repaired;
var (stopped, injected) = (false, false);
try
{
    injected = await Cluster.StartAsync(file, TimeSpan.FromSeconds(15));
    while (injected && !finish.IsCancellationRequested && load.Now - broken < Chaos && !stopped)
    {
        await Task.Delay(250);
        stopped = button.ShouldStop(load.Customers, broken, load.Now);
    }
}
finally
{
    repaired = load.Now;
    await Cluster.StopAsync(file);
}
if (!injected)
{
    Console.WriteLine("  Chaos Mesh has broken nothing (look at: kubectl describe). A green result would mean nothing.");
    await finish.CancelAsync();
    await customers;
    return 4;
}
var clean = load.Now;
if (!finish.IsCancellationRequested) await Task.Delay(TimeSpan.FromSeconds(After));
var end = load.Now;
await finish.CancelAsync();
await customers;

var during = steady.Check(Between(broken, repaired));
Console.WriteLine($"  chaos     {during}{(stopped ? $"   STOPPED after {repaired - broken:0} s" : "")}");
if (during.Holds && during.P99 < 2 * normal.P99 && during.Accepted >= normal.Accepted)
    Console.WriteLine("            Nobody has noticed anything. Is the shop that good, or has the chaos missed it? Look for proof before you celebrate.");
Console.WriteLine($"  each second, customers without an order: {string.Join(' ', Enumerable.Range(0, (int)Math.Ceiling(end - broken)).Select(s => Lost(broken + s) + (broken + s < repaired && broken + s + 1 >= repaired ? " |" : "")))}");
Console.WriteLine($"  after     {(Recovery.Seconds(steady, load.Customers, clean, end) is { } seconds ? $"steady again {clean - repaired + seconds:0} s after the order to stop" : "NOT steady again")}");
Console.WriteLine($"  answers   {string.Join(", ", load.Answers.OrderBy(a => a.Key).Select(a => $"{a.Value} x {a.Key}"))}");

var books = await Books.OpenAsync();
for (var watch = Stopwatch.StartNew(); books.NotCollectedYet > 0 && watch.Elapsed < TimeSpan.FromSeconds(20); books = await Books.OpenAsync()) await Task.Delay(1000);
var lost = books.ChargedWithoutOrder - old.ChargedWithoutOrder;
Console.WriteLine($"  the books {(lost == 0 && books.PaidWithoutCharge == 0 && books.NotCollectedYet == 0 ? "agree" : $"{lost} customers paid and have no order, {books.PaidWithoutCharge} orders are called paid and are not, {books.NotCollectedYet} are still unpaid")}");

var holds = during.Holds && lost == 0;
Console.WriteLine($"  => the shop {(holds ? "HOLDS" : "BREAKS")}. {(holds == prediction.Holds ? "As you said." : "You said the opposite: this is what the experiment was for.")}");
return holds ? 0 : 1;

Customer[] Between(double from, double to) => [.. load.Customers.Where(c => c.At >= from && c.At < to)];
int Lost(double from) => load.Customers.Count(c => c.At >= from && c.At < from + 1 && !c.Accepted);
