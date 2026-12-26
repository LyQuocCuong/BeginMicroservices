using ShopFlow.Drill;

// dotnet run -c Release --project src/ShopFlow.Drill -- <command>      (needs: docker compose up -d --wait)
var heartbeat = !(args.Contains("--heartbeat") && args[Array.IndexOf(args, "--heartbeat") + 1] == "no");
await using var bench = await Bench.OpenAsync();
switch (args.FirstOrDefault())
{
    case "crash": await Crash.RunAsync(bench, heartbeat); break;     // kill the worker while 50 orders are on their way
    case "deploy": await Deploy.NewStepAsync(bench); break;          // Break 1: a new step without Patched()
    case "clock": await Deploy.MachineClockAsync(bench); break;      // Break 2: DateTimeOffset.UtcNow inside the workflow
    case "wait": await Waiting.RunAsync(bench); break;               // 1,000 orders that wait three days
    case "price": await Price.RunAsync(bench); break;                // what Temporal costs per order
    case "record": await Deploy.RecordAsync(bench, args[1]); break;  // writes a history file for the replay test
    default: Console.WriteLine("crash [--heartbeat no] | deploy | clock | wait | price | record <file>"); break;
}
