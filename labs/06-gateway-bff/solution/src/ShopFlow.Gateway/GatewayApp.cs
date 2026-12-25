using Yarp.ReverseProxy.Transforms;

namespace ShopFlow.Gateway;

/// <summary>Routing and the concerns every service shares: who is calling, and how often. Nothing about orders or prices.</summary>
public static class GatewayApp
{
    public static async Task<WebApplication> CreateAsync(string[] args, Action<WebApplication>? extra = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = args, ContentRootPath = AppContext.BaseDirectory });
        builder.Services.AddSingleton<ClientDirectory>();
        await builder.AddClientRateLimitingAsync();
        builder.Services.AddReverseProxy()
            .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"))
            .AddTransforms(context => context.AddRequestTransform(ClientHeaders.ForwardAsync));
        var app = builder.Build();

        app.MapGet("/health", () => "ok");
        app.UseMiddleware<ClientIdentityMiddleware>();   // first who, then how often: the limiter partitions by client
        app.UseRateLimiter();
        extra?.Invoke(app);
        app.MapReverseProxy();
        return app;
    }
}
