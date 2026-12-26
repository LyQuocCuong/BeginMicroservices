using Aspire.Hosting.Dotnet;

// The whole of this lab: three services, a database and a broker. dotnet run --project src/ShopFlow.AppHost
var builder = DistributedApplication.CreateBuilder(args);
var database = builder.AddPostgres("postgres").WithImageTag("17-alpine").AddDatabase("ordering-db", databaseName: "ordering");
var rabbitmq = builder.AddRabbitMQ("rabbitmq").WithImageTag("4.4");

var catalog = AddService("catalog", "ShopFlow.Catalog");
var ordering = AddService("ordering", "ShopFlow.Ordering")
    .WithReference(database, connectionName: "database").WaitFor(database)
    .WithReference(rabbitmq)
    .WithEnvironment("Catalog__Url", catalog.GetEndpoint("http"));
AddService("payment", "ShopFlow.Payment").WithReference(rabbitmq);
// The old end-to-end tests cannot move a clock, so they ask for a system in which 15 minutes are a few seconds.
if (builder.Configuration["PaymentWindow"] is { } window) ordering.WithEnvironment("Ordering__PaymentWindow", window);

builder.Build().Run();

IResourceBuilder<DotnetProjectResource> AddService(string name, string project) =>
    builder.AddDotnetProject(name, $"../{project}/{project}.csproj").WithHttpHealthCheck("/health");

public partial class Program;
