using ShopFlow.SharedDb;

// dotnet run --project src/ShopFlow.SharedDb             → one database shared by four services
// dotnet run --project src/ShopFlow.SharedDb -- --own    → a database per service
using Landscape landscape = args.Contains("--own") ? new DatabasePerService() : new SharedDatabase();

Print("Before", landscape.CallEveryService());
landscape.CatalogTeamRenamesPriceColumn();
Print("After Catalog (and only Catalog) deployed", landscape.CallEveryService());

static void Print(string title, IReadOnlyList<ServiceHealth> services)
{
    Console.WriteLine($"== {title}: {services.Count(s => !s.Works)} of {services.Count} services broken");
    foreach (var s in services) Console.WriteLine($"   {(s.Works ? "OK  " : "DOWN")} {s.Service,-10} {s.Detail}");
}
