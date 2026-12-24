using ShopFlow.Migrator;
using ShopFlow.Shop;
using ShopFlow.Shop.Migration;

// dotnet run --project src/ShopFlow.Migrator -- <command>
const string usage = """
    reset                              drop the lab's tables, seed 20,000 products and 200,000 orders, phase OldOnly
    status                             phase, totals of both databases, invariant
    backfill [--batch 500] [--pause 5] copy existing rows, old to new (safe to repeat)
    verify                             compare every row
    repair                             copy the differing rows again
    switch <phase> [--force]           OldOnly | DualWrite | ReadNew | NewPrimary | NewOnly
    rehearse [--url http://localhost:5120] [--break read-early]
                                       RESETS the data, then runs the whole migration under order load
    """;

await using var databases = new Databases(Environment.GetEnvironmentVariable("LAB02_SERVER") ?? Databases.DefaultServer, poolSize: 10);
var migrator = Migrator.Create(databases);
var ct = CancellationToken.None;

switch (args.FirstOrDefault())
{
    case "reset":
        await databases.ResetAsync();
        goto case "status";
    case "status":
        Console.WriteLine($"phase {await migrator.PhaseAsync(ct)}");
        foreach (var (name, db) in new[] { ("old", databases.Old), ("new", databases.New) })
        {
            var t = await new StockStore(db).TotalsAsync(ct);
            Console.WriteLine($"  {name}: {t.StockRows,7:N0} products {t.Reservations,8:N0} reservations  reserved {t.Reserved,8:N0}  invariant {(t.InvariantHolds ? "ok" : "BROKEN")}");
        }
        return 0;
    case "backfill":
        var b = await migrator.BackfillAsync(int.Parse(Option("--batch", "500")), TimeSpan.FromMilliseconds(int.Parse(Option("--pause", "5"))), ct);
        Console.WriteLine($"copied {b.Stock:N0} products and {b.Reservations:N0} reservations in {b.Batches} batches, {b.Elapsed.TotalSeconds:F1} s");
        return 0;
    case "verify":
        return Print(await migrator.VerifyAsync(ct));
    case "repair":
        return Print(await migrator.RepairAsync(await migrator.VerifyAsync(ct), ct));
    case "switch" when args.Length > 1 && Enum.TryParse<Phase>(args[1], out var to):
        var result = await migrator.SwitchAsync(to, args.Contains("--force"), ct);
        Console.WriteLine(result.Switched
            ? $"{result.From} -> {result.To}, writes held back for {result.WritesHeldBack.TotalMilliseconds:F0} ms"
            : $"REFUSED {result.From} -> {result.To}: {result.Refused}");
        return result.Switched ? 0 : 1;
    case "rehearse":
        try { return await new Rehearsal(databases, migrator, Option("--url", "http://localhost:5120")).RunAsync(Option("--break", ""), ct); }
        catch (InvalidOperationException ex) { Console.WriteLine($"STOPPED: {ex.Message}"); return 1; }
    default:
        Console.WriteLine(usage);
        return 2;
}

string Option(string name, string fallback) => Array.IndexOf(args, name) is >= 0 and var i && i + 1 < args.Length ? args[i + 1] : fallback;

static int Print(Difference d)
{
    Console.WriteLine($"{d.Stock.Count} products and {d.Reservations.Count} reservations differ");
    foreach (var sku in d.Stock.Take(5)) Console.WriteLine($"  {sku}");
    return d.Count == 0 ? 0 : 1;
}
