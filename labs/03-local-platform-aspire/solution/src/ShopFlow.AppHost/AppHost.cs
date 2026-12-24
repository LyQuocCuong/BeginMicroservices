using Aspire.Hosting.Dotnet;

// dotnet run --project src/ShopFlow.AppHost   → the whole of ShopFlow, plus the dashboard.
var builder = DistributedApplication.CreateBuilder(args);

// One server on a laptop, one DATABASE per service: nobody has a connection string to somebody else's tables (Lab 02).
var postgres = builder.AddPostgres("postgres").WithImageTag("17-alpine");

var catalog = AddService("catalog", "ShopFlow.Catalog");
var inventory = AddService("inventory", "ShopFlow.Inventory");
AddService("ordering", "ShopFlow.Ordering")
    // Service discovery only. No WaitFor(inventory): in production nobody starts services in a nice order either.
    .WithReference(catalog)
    .WithReference(inventory);

builder.Build().Run();

IResourceBuilder<DotnetProjectResource> AddService(string name, string project)
{
    var database = postgres.AddDatabase($"{name}-db", databaseName: name);
    return builder.AddDotnetProject(name, $"../Services/{project}/{project}.csproj")
        .WithReference(database, connectionName: "database")
        .WaitFor(database)
        .WithHttpHealthCheck("/health/ready");
}

public partial class Program;
