// dotnet run --project src/ShopFlow.AppHost   -> should start the whole of ShopFlow, plus the dashboard.
var builder = DistributedApplication.CreateBuilder(args);

var postgres = builder.AddPostgres("postgres").WithImageTag("17-alpine");

// TODO Lab 03 (5): describe the system. For each of "catalog", "inventory" and "ordering":
//   - its own database on this server: postgres.AddDatabase("catalog-db", databaseName: "catalog")
//   - the project: builder.AddDotnetProject("catalog", "../Services/ShopFlow.Catalog/ShopFlow.Catalog.csproj")
//   - .WithReference(database, connectionName: "database").WaitFor(database).WithHttpHealthCheck("/health/ready")
//   Ordering also needs .WithReference(...) to the two services it calls. Should it WaitFor them too?

builder.Build().Run();

public partial class Program;
