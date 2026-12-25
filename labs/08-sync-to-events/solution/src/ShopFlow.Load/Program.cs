using System.Globalization;
using ShopFlow.Load;

// dotnet run --project src/ShopFlow.Load -c Release -- <command>        needs: docker compose up -d --wait
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
await using var shop = new Shop();
try
{
    switch (args.FirstOrDefault())
    {
        case "up": await Scenarios.UpAsync(shop, args.Contains("--thin"), stop.Token); break;
        case "latency": await Scenarios.LatencyAsync(shop, stop.Token); break;
        case "outage": await Scenarios.OutageAsync(shop, stop.Token); break;
        case "availability": await Scenarios.AvailabilityAsync(shop, stop.Token); break;
        case "thin": await Scenarios.ThinAsync(shop, stop.Token); break;
        default: Console.WriteLine("commands: up [--thin] | latency | outage | availability | thin"); return 1;
    }
    return 0;
}
catch (OperationCanceledException) { return 0; }
