using Aspire.Hosting.Dotnet;

// dotnet run --project src/ShopFlow.AppHost   → the whole of ShopFlow, plus the dashboard.
var builder = DistributedApplication.CreateBuilder(args);

// One server on a laptop, one DATABASE per service: nobody has a connection string to somebody else's tables (Lab 02).
var postgres = builder.AddPostgres("postgres").WithImageTag("17-alpine").WithArgs("-c", "max_connections=300");
var rabbitmq = builder.AddRabbitMQ("rabbitmq").WithImageTag("4.4").WithManagementPlugin();
var redis = builder.AddRedis("redis").WithImageTag("8.8.6-alpine");

// WithReference between services is service discovery only. No WaitFor on a neighbour or on RabbitMQ: in production nobody
// starts things in a nice order either, and every service copes with that by itself.
var catalog = WithDatabase(AddService("catalog", "ShopFlow.Catalog"));
var inventory = WithDatabase(AddService("inventory", "ShopFlow.Inventory")).WithReference(rabbitmq);
var ordering = WithDatabase(AddService("ordering", "ShopFlow.Ordering")).WithReference(rabbitmq)
    .WithReference(catalog)
    .WithReference(inventory);

// Consumers: nobody calls them, so nobody has a reference to them.
WithDatabase(AddService("payment", "ShopFlow.Payment")).WithReference(rabbitmq);
WithDatabase(AddService("notification", "ShopFlow.Notification")).WithReference(rabbitmq);

var bff = AddService("web-bff", "ShopFlow.Web.Bff")
    .WithReference(ordering)
    .WithReference(catalog)
    .WithReference(inventory);
AddService("gateway", "ShopFlow.Gateway")
    .WithReference(redis)
    .WithReference(bff)
    .WithReference(ordering)
    .WithReference(catalog)
    .WithExternalHttpEndpoints();   // the only public entry

builder.Build().Run();

IResourceBuilder<DotnetProjectResource> AddService(string name, string project) =>
    builder.AddDotnetProject(name, $"../Services/{project}/{project}.csproj").WithHttpHealthCheck("/health/ready");

IResourceBuilder<DotnetProjectResource> WithDatabase(IResourceBuilder<DotnetProjectResource> service)
{
    var database = postgres.AddDatabase($"{service.Resource.Name}-db", databaseName: service.Resource.Name);
    return service.WithReference(database, connectionName: "database").WaitFor(database);
}

public partial class Program;
