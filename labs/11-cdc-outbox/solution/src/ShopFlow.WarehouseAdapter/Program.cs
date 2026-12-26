using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ShopFlow.Cdc;
using ShopFlow.WarehouseAdapter;

var builder = Host.CreateApplicationBuilder(args);
var options = new AdapterOptions(builder.Configuration["Kafka"] ?? "localhost:21101");
builder.Services.AddSingleton(options).AddHostedService<AdapterWorker>();
await Topics.CreateAsync(options.Kafka, options.Topic);
await builder.Build().RunAsync();
