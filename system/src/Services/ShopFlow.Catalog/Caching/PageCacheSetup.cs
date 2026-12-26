using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using OpenTelemetry.Metrics;

namespace ShopFlow.Catalog.Caching;

public static class PageCacheSetup
{
    /// <summary>No "ready" check for Redis, on purpose: a dead cache must not take the shop out of rotation.</summary>
    public static void AddPageCache(this WebApplicationBuilder builder)
    {
        var settings = builder.Configuration.GetSection("Cache").Get<CacheSettings>() ?? new CacheSettings();
        var redis = builder.Configuration.GetConnectionString("redis")
            ?? throw new InvalidOperationException("ConnectionStrings:redis is not configured. Start the system with the AppHost, or set ConnectionStrings__redis.");

        builder.Services.AddSingleton(settings);
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<CacheMetrics>();
        builder.Services.AddSingleton<DatabaseGate>();
        builder.Services.AddSingleton<StalePages>();
        builder.Services.AddSingleton(_ => new RedisConnection(redis));
        builder.Services.AddSingleton<IDistributedCache>(services => ActivatorUtilities.CreateInstance<GuardedRedis>(services, (IDistributedCache)new RedisCache(new RedisCacheOptions
        {
            InstanceName = "catalog:",
            ConnectionMultiplexerFactory = () => services.GetRequiredService<RedisConnection>().GetAsync(),
        })));
        builder.Services.AddMemoryCache(options => options.SizeLimit = settings.MemoryLimitMb * 1024L * 1024);
        builder.Services.AddHybridCache();   // finds the memory cache and IDistributedCache by itself
        builder.Services.ConfigureOpenTelemetryMeterProvider(metrics => metrics.AddMeter(CacheMetrics.MeterName));
    }
}
