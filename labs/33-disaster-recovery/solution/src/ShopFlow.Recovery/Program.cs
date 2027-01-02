using System.Diagnostics;
using System.Net.Http.Json;
using ShopFlow.Recovery;

// trade <seconds> [per second]                                   customers
// reconcile [minutes]                                            compare the books of the three services
// repair --ticket SF-1 --by name [--max 100] [--apply]           fill what is missing in Inventory. Without --apply it only tells.
// skip --ticket SF-1 --by name                                   Kafka has deleted events that Inventory needs: go on behind them
using var ordering = new HttpClient { BaseAddress = new("http://127.0.0.1:5440") };
using var inventory = new HttpClient { BaseAddress = new("http://127.0.0.1:5441") };
using var payment = new HttpClient { BaseAddress = new("http://127.0.0.1:5442") };
string? Option(string name) => Array.IndexOf(args, name) is >= 0 and var at && at + 1 < args.Length ? args[at + 1] : null;
int Number(int at, int otherwise) => args.Length > at && int.TryParse(args[at], out var number) ? number : otherwise;

switch (args.FirstOrDefault())
{
    case "trade": return await TradeAsync(Number(1, 30), Number(2, 50));
    case "reconcile":
        var differences = await CompareAsync(TimeSpan.FromMinutes(Number(1, 60)));
        return differences.Count == 0 ? 0 : 1;
    case "repair": return await RepairAsync(Option("--ticket"), Option("--by"), int.Parse(Option("--max") ?? "100"), args.Contains("--apply"));
    case "skip":
        using (var answer = await inventory.PostAsJsonAsync("/corrections/skip-lost-events", new { ticket = Option("--ticket"), approvedBy = Option("--by") }))
            Console.WriteLine(await answer.Content.ReadAsStringAsync());
        return 0;
    default: Console.Error.WriteLine("trade | reconcile | repair | skip"); return 2;
}

async Task<int> TradeAsync(int seconds, int perSecond)
{
    var clock = Stopwatch.StartNew();
    var customers = new List<Task<bool>>();
    for (var n = 0; n < seconds * perSecond; n++)
    {
        var wait = TimeSpan.FromSeconds((double)n / perSecond) - clock.Elapsed;
        if (wait > TimeSpan.Zero) await Task.Delay(wait);
        customers.Add(BuyAsync(n));
    }
    var answers = await Task.WhenAll(customers);
    Console.WriteLine($"{answers.Count(a => a)} of {answers.Length} customers have an order.");
    return 0;
}

async Task<bool> BuyAsync(int n)
{
    try { using var answer = await ordering.PostAsJsonAsync("/orders", new { product = $"p{1 + n % 20}", quantity = 1 + n % 3 }); return answer.IsSuccessStatusCode; }
    catch (HttpRequestException) { return false; }
}

async Task<IReadOnlyList<Difference>> CompareAsync(TimeSpan window)
{
    // Orders of the last ten seconds are still on their way. Without this line every run finds "errors" that are none.
    var to = DateTimeOffset.UtcNow.AddSeconds(-10);
    var range = $"/books?from={Uri.EscapeDataString((to - window).ToString("O"))}&to={Uri.EscapeDataString(to.ToString("O"))}";
    var orders = (await ordering.GetFromJsonAsync<Line[]>(range))!;
    var reservations = (await inventory.GetFromJsonAsync<Line[]>(range))!;
    var charges = (await payment.GetFromJsonAsync<Line[]>(range))!;
    Console.WriteLine($"{orders.Length} orders, {reservations.Length} reservations, {charges.Length} charges since {(to - window).ToLocalTime():HH:mm:ss}");
    var found = Books.Compare(orders, reservations, charges);
    if (found.Count == 0) Console.WriteLine("  The books agree.");
    foreach (var kind in found.GroupBy(d => d.Finding))
        Console.WriteLine($"  {kind.Key}: {kind.Count()} (ordered between {kind.Min(d => d.Line.OrderedAt).ToLocalTime():HH:mm:ss} and {kind.Max(d => d.Line.OrderedAt).ToLocalTime():HH:mm:ss}, for example {kind.First().Line.Id})");
    return found;
}

async Task<int> RepairAsync(string? ticket, string? by, int max, bool apply)
{
    var plan = Plan.For(await CompareAsync(TimeSpan.FromMinutes(60)), max);
    Console.WriteLine($"Plan: reserve {plan.Reserve.Count} orders in Inventory. {plan.ForPeople} differences are for people to decide.");
    if (plan.Refused is { } refused) { Console.Error.WriteLine($"  {refused}"); return 1; }
    if (!apply) { Console.WriteLine("  Nothing has been changed. Add --apply when a second person has read this."); return 0; }
    var changed = 0;
    foreach (var line in plan.Reserve)
    {
        using var answer = await inventory.PostAsJsonAsync("/corrections", new { line.Id, line.Product, line.Quantity, line.OrderedAt, ticket, approvedBy = by });
        if (!answer.IsSuccessStatusCode) { Console.Error.WriteLine($"  Stopped after {changed}: {await answer.Content.ReadAsStringAsync()}"); return 1; }
        if ((await answer.Content.ReadFromJsonAsync<Answer>())!.Changed) changed++;
    }
    Console.WriteLine($"  {changed} orders reserved, every one with ticket {ticket} and the name {by} in the list of corrections.");
    return 0;
}

internal sealed record Answer(bool Changed);
