using ShopFlow.Gateway;
using ShopFlow.ServiceDefaults;
using ShopFlow.ServiceDefaults.Telemetry;
using Yarp.ReverseProxy.Transforms;

// The only public entry: routing, which PROGRAM is calling (API key), how often. Nothing about orders or prices, and it does not
// check who the USER is: the token goes through as it is, and every service checks it, because not every caller comes through here.
var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.AddClientRateLimiting();
builder.AddTrustedProxies();
builder.Services.AddSingleton<ClientDirectory>();
builder.Services.AddSli(CheckoutSli.Slo);
builder.Services.AddReverseProxy()
    .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"))
    .AddServiceDiscoveryDestinationResolver()   // "http://ordering" in appsettings.json → wherever ordering runs
    .AddTransforms(context => context.AddRequestTransform(ClientIdentity.ForwardAsync));

builder.AddWarmUpRequest("/api/products/warm-up");   // through the limiter, Redis and YARP to a neighbour: 404

var app = builder.Build();
app.UseForwardedHeaders();    // before everything that asks for the address of the caller
app.UseServiceDefaults();     // no "ready" check for Redis: without it the gateway still works, with local limits
app.UseClientIdentity();      // first who, then how often: the limiter counts per client
app.UseRateLimiter();
app.UseCheckoutSli();         // last: only what we let in counts for the promise
app.MapReverseProxy();
app.Run();
