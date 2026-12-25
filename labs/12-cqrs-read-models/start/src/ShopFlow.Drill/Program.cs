using System.Globalization;
using Confluent.Kafka.Admin;
using ShopFlow.Drill;
using ShopFlow.ReadModels;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
Console.OutputEncoding = System.Text.Encoding.UTF8;
var options = args.Skip(1).Select((a, i) => (a, next: args.Skip(1).ElementAtOrDefault(i + 1))).Where(x => x.a.StartsWith("--", StringComparison.Ordinal))
    .ToDictionary(x => x.a[2..], x => x.next is { } v && !v.StartsWith("--", StringComparison.Ordinal) ? v : "true", StringComparer.OrdinalIgnoreCase);
string Option(string name, string otherwise) => options.GetValueOrDefault(name, otherwise);

var models = new ReadModelSet(new ReadModelOptions());
try
{
    switch (args.FirstOrDefault())
    {
        case "seed":            // --orders 20000 (use the same number for Shop:Orders)
            await Drills.SeedAsync(models, int.Parse(Option("orders", "20000")));
            break;

        case "status":
            await Drills.StatusAsync(models);
            break;

        case "measure":         // needs Shop (5220) and OrderHistory (5221)
            await new MeasureDrill(Option("shop", "http://localhost:5220"), Option("history", "http://localhost:5221")).RunAsync();
            break;

        case "out-of-order":    // Break 1, in a topic and a database of its own    --orders 2000
            await Drills.OutOfOrderAsync(models, int.Parse(Option("orders", "2000")));
            break;

        case "rebuild":         // builds v2 next to v1 under load, swaps, rolls back
            await new RebuildDrill(models, Option("history", "http://localhost:5221")).RunAsync(keep: options.ContainsKey("keep"));
            break;

        case "short-retention": // Break 2, in a topic and a database of its own    --orders 2000
            await Drills.ShortRetentionAsync(models, int.Parse(Option("orders", "2000")));
            break;

        case "compare":         // --from v1 --to v2
            Drills.Print(await models.Switch.CompareAsync(Option("from", "v1"), Option("to", "v2")));
            break;

        case "switch":          // --to v2 | v1    --force
            var to = Option("to", "v2");
            var comparison = await models.Switch.SwitchAsync(to, options.ContainsKey("force"));
            Drills.Print(comparison);
            Console.WriteLine(await models.Switch.LiveAsync() == to ? $"{to} is live" : $"REFUSED  {to} is not the same as the live generation");
            break;

        case "drop":            // --generation v1
            await models.DropAsync(Option("generation", "v1"));
            Console.WriteLine($"{Option("generation", "v1")} removed");
            break;

        case "erase":           // --customer C-00002
            var customer = Option("customer", "C-00002");
            Console.WriteLine($"before  {await Drills.FindAsync(models, customer)}");
            var erasure = await models.Eraser.EraseAsync(customer);
            Console.WriteLine($"key destroyed: {erasure.KeyDestroyed}, documents cleaned: {erasure.Documents}");
            Console.WriteLine($"after   {await Drills.FindAsync(models, customer)}");
            break;

        default:
            Console.WriteLine("seed | status | measure | out-of-order | rebuild | short-retention | compare | switch | drop | erase   (options: see Program.cs)");
            return 1;
    }
}
catch (InvalidOperationException e) { Console.WriteLine($"REFUSED  {e.Message}"); return 1; }
return 0;
