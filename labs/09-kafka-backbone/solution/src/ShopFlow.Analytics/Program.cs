using Confluent.Kafka;
using ShopFlow.Streaming;

// One team that reads orders.v1. Run it again with another group id and you have the next team:
//   dotnet run --project src/ShopFlow.Analytics
//   dotnet run --project src/ShopFlow.Analytics -- --Feed:GroupId=fraud.v1 --Feed:WorkPerEvent=00:00:00.0010000 --urls http://localhost:5191
var builder = WebApplication.CreateBuilder(args);
if (builder.Configuration["urls"] is null) builder.WebHost.UseUrls("http://localhost:5190");

var feed = builder.Configuration.GetSection("Feed").Get<FeedOptions>() ?? new FeedOptions();
builder.Services.AddSingleton(feed);
builder.Services.AddSingleton(_ => new SalesStore(feed.Database ?? Path.Combine("out", $"{feed.GroupId}.db")));
builder.Services.AddSingleton<OrderFeed>();
builder.Services.AddHostedService(services => services.GetRequiredService<OrderFeed>());
builder.Services.AddSingleton(_ => new AdminClientBuilder(new AdminClientConfig { BootstrapServers = feed.BootstrapServers }).Build());
builder.Services.AddSingleton(services => new GroupOffsets(services.GetRequiredService<IAdminClient>(), feed.BootstrapServers));

var app = builder.Build();
app.MapGet("/sales", (SalesStore store) => store.Report());
app.MapGet("/lag", async (GroupOffsets offsets) =>
{
    var partitions = await offsets.LagAsync(feed.GroupId, feed.Topic);
    return new { group = feed.GroupId, lag = partitions.Sum(p => p.Lag), partitions };
});
app.Run();
