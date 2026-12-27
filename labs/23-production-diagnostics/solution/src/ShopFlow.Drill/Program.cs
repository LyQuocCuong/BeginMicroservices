using System.Globalization;
using ShopFlow.Drill;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
string[] releases = ["healthy", "amber", "blue", "coral", "dune"];
try
{
    if (args is ["run", var release, .. var rest] && releases.Contains(release) && (rest is [] || (rest is [var s] && int.TryParse(s, out _))))
    {
        await Day.RunAsync(release, rest is [var seconds] ? int.Parse(seconds) : null);
        return 0;
    }
    Console.WriteLine($"""
        dotnet run --project src/ShopFlow.Drill -- run <release> [seconds]

          release   {string.Join(", ", releases)}
          seconds   how long. Without it: until Ctrl+C

        One second here is about four minutes of the shop: a quiet afternoon first, and after 20 seconds the evening.
        """);
    return 2;
}
catch (InvalidOperationException e) { Console.Error.WriteLine($"Stopped: {e.Message}"); return 1; }
