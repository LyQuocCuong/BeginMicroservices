using System.Globalization;
using ShopFlow.Cdc;
using ShopFlow.Drill;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var options = args.Skip(1).Chunk(2).Where(p => p.Length == 2).ToDictionary(p => p[0].TrimStart('-'), p => p[1], StringComparer.OrdinalIgnoreCase);
string Option(string name, string otherwise) => options.GetValueOrDefault(name, otherwise);

await using var lab = new LabStack();
switch (args.FirstOrDefault())
{
    case "setup":           // databases, tables, topics
        await lab.SetupAsync();
        Console.WriteLine("ready: databases ordering, warehouse, analytics; topics orders.v1, shipments.v1");
        break;

    case "connect":         // --file outbox | warehouse
        var file = Option("file", "outbox");
        await lab.Connect.PutAsync(file, ConnectClient.Load(file));
        await lab.Connect.ResumeAsync(file);
        Console.WriteLine($"{file}: {await lab.Connect.UntilRunningAsync(file)}");
        break;

    case "status":
        await lab.PrintStatusAsync();
        break;

    case "legacy":          // --delivery 1 --order SO-1 --status S
        await lab.LegacyAsync(int.Parse(Option("delivery", "1")), Option("order", "SO-1"), Option("status", "S")[0]);
        break;

    case "measure":         // --relay none | poll | cdc   --interval 1000 (ms)   --rate 200   --seconds 20   --history 500000   --index yes | no
        await new RelayDrill(lab).RunAsync(Option("relay", "cdc"), int.Parse(Option("interval", Option("relay", "cdc") == "cdc" ? "50" : "1000")), int.Parse(Option("rate", "200")),
            int.Parse(Option("seconds", "20")), int.Parse(Option("history", "500000")), Option("index", "yes") == "yes");
        break;

    case "wal":             // --orders 10000    Break 1: the connector is stopped while the shop sells
        await new SlotDrill(lab).FillAsync(int.Parse(Option("orders", "10000")));
        break;

    case "quiet":           // --heartbeat yes | no    the connector runs, but only OTHER tables change
        await new SlotDrill(lab).QuietAsync(Option("heartbeat", "yes") == "yes");
        break;

    case "lost-slot":       // --rows keep | delete    Break 1: max_slot_wal_keep_size protects the disk; what does it cost?
        await new SlotDrill(lab).LoseAsync(Option("rows", "keep") == "keep");
        break;

    case "rename":          // Break 2: a private column gets a better name
        await new RenameDrill(lab).RunAsync();
        break;

    default:
        Console.WriteLine("setup | connect | status | legacy | measure | wal | quiet | lost-slot | rename   (options: see Program.cs)");
        return 1;
}
return 0;
