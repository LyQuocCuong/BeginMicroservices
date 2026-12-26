using ShopFlow.Gateway;
using ShopFlow.ServiceDefaults;
using Yarp.ReverseProxy.Transforms;

// The only public entry: routing, who is calling, how often. Nothing about orders or prices.
var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.AddClientRateLimiting();
builder.Services.AddSingleton<ClientDirectory>();
builder.Services.AddReverseProxy()
    .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"))
    .AddServiceDiscoveryDestinationResolver()   // "http://ordering" in appsettings.json → wherever ordering runs
    .AddTransforms(context => context.AddRequestTransform(ClientIdentity.ForwardAsync));

var app = builder.Build();
app.UseServiceDefaults();     // no "ready" check for Redis: without it the gateway still works, with local limits
app.UseClientIdentity();      // first who, then how often: the limiter counts per client
app.UseRateLimiter();
app.MapReverseProxy();
app.Run();
