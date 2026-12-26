using Confluent.Kafka;
using Confluent.SchemaRegistry;
using ShopFlow.Streaming;

// The billing service: reads orders.v1, books every event once.
//   dotnet run --project src/ShopFlow.Billing
//   dotnet run --project src/ShopFlow.Billing -- --Consumer:SchemaVersion=1 --Consumer:OnPoison=Stop      (the program of last month)
var builder = WebApplication.CreateBuilder(args);
if (builder.Configuration["urls"] is null) builder.WebHost.UseUrls("http://localhost:5200");

var options = builder.Configuration.GetSection("Consumer").Get<ConsumerOptions>() ?? new ConsumerOptions();
builder.Services.AddSingleton(options);
builder.Services.AddSingleton(_ => new Ledger(builder.Configuration["Database"] ?? Path.Combine("out", $"{options.GroupId}.db"),
    builder.Configuration.GetSection("Currencies").Get<string[]>() ?? []));
builder.Services.AddSingleton(_ => new DeadLetters(options.BootstrapServers, options.Topic, options.GroupId));
builder.Services.AddSingleton<ISchemaRegistryClient>(_ => new CachedSchemaRegistryClient(new SchemaRegistryConfig { Url = options.Registry }));
builder.Services.AddSingleton<IOrderReader>(s => new OrderReader(s.GetRequiredService<ISchemaRegistryClient>(), OrderSchemas.Version(options.SchemaVersion)));
builder.Services.AddSingleton(_ => new AdminClientBuilder(new AdminClientConfig { BootstrapServers = options.BootstrapServers }).Build());
builder.Services.AddHostedService<OrderConsumer>();

var app = builder.Build();
app.MapGet("/ledger", (Ledger ledger) => ledger.Report());
app.MapGet("/lag", async (IAdminClient admin) =>
{
    var partitions = await admin.LagAsync(options.BootstrapServers, options.GroupId, options.Topic);
    return new { group = options.GroupId, lag = partitions.Sum(p => p.Lag), partitions };
});
app.Run();
