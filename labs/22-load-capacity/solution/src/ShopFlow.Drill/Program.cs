using System.Globalization;
using ShopFlow.Drill;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
try
{
    switch (args)
    {
        case ["up", var replicas] when int.TryParse(replicas, out var n) && n is >= 1 and <= 20: await Shop.UpAsync(n); return 0;
        case ["run", var script, .. var settings] when settings.All(s => s.Contains('=')): await LoadTest.RunAsync(script, settings); return 0;
        case ["plan", .. var peaks] when peaks.All(p => double.TryParse(p, out _)): Plan.Print([.. peaks.Select(double.Parse)]); return 0;
    }
    Console.WriteLine("""
        dotnet run --project src/ShopFlow.Drill -- <command>

          up <replicas>                  build the shop, and start it with so many replicas (0.5 CPU each)
          run <script> [NAME=value ...]  play k6/<script>.js against it, and watch who is busy meanwhile
          plan [visits per second ...]   how many replicas? From what the last "run" has measured
        """);
    return 2;
}
catch (InvalidOperationException e) { Console.Error.WriteLine($"Stopped: {e.Message}"); return 1; }
