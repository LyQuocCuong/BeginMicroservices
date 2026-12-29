using ShopFlow.Shipping;

// No web server: this service only listens to Kafka. It gets its work by asking for it, so nothing has to find it.
var builder = Host.CreateApplicationBuilder(args);
builder.Services.Configure<ShippingOptions>(builder.Configuration.GetSection("Shipping"));
builder.Services.AddHostedService<LabelPrinter>();
await builder.Build().RunAsync();
