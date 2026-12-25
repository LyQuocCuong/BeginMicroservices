using System.Globalization;
using System.Threading.RateLimiting;
using StackExchange.Redis;

namespace ShopFlow.Gateway;

public enum LimitStore { Off, Memory, Redis }

public sealed record RateLimitSettings
{
    public LimitStore Store { get; init; }
    public int WindowMs { get; init; } = 1000;
    public int Replicas { get; init; } = 1;
    public string Redis { get; init; } = "";
    public string KeyPrefix { get; init; } = "rl:";
    public int RedisDeadlineMs { get; init; } = 100;
    public int RedisRetryMs { get; init; } = 1000;

    public TimeSpan Window => TimeSpan.FromMilliseconds(WindowMs);
}

public static class ClientRateLimiting
{
    public const string Policy = "per-client";   // the name used by the routes in appsettings.json

    public static async Task AddClientRateLimitingAsync(this WebApplicationBuilder builder)
    {
        var settings = builder.Configuration.GetSection("RateLimiting").Get<RateLimitSettings>()!;
        if (settings.Store == LimitStore.Redis)
        {
            var redis = await ConnectionMultiplexer.ConnectAsync(RedisCounter.Options(settings.Redis));
            builder.Services.AddSingleton<IConnectionMultiplexer>(_ => redis);
            builder.Services.AddSingleton(services => new RedisCounter(redis, settings, services.GetRequiredService<ILogger<RedisCounter>>()));
        }

        builder.Services.AddRateLimiter(options =>
        {
            // TODO Lab 06 (3): a refused request gets 429 (the default is 503), a problem+json body, and a Retry-After header in
            // whole seconds, at least 1. The limiter puts the waiting time into the metadata of the lease (MetadataName.RetryAfter).
            options.AddPolicy(Policy, context => Partition(context, settings));
        });
    }

    /// <summary>One counter per client: a noisy partner uses up its own permits, not those of the others.</summary>
    private static RateLimitPartition<string> Partition(HttpContext context, RateLimitSettings settings)
    {
        var client = context.Client();
        return settings.Store switch
        {
            // TODO Lab 06 (3): one fixed window PER CLIENT, with the client's own limit. LocalWindow below has the options.
            LimitStore.Memory => RateLimitPartition.GetNoLimiter(client.Id),
            LimitStore.Redis => RateLimitPartition.Get<string>(client.Id, _ => new RedisFixedWindowLimiter(
                context.RequestServices.GetRequiredService<RedisCounter>(), client.Id, client.PermitLimit, settings)),
            _ => RateLimitPartition.GetNoLimiter(client.Id)
        };
    }

    // QueueLimit 0: a gateway that parks excess requests only moves the queue from the service to itself.
    internal static FixedWindowRateLimiterOptions LocalWindow(int limit, RateLimitSettings settings) =>
        new() { PermitLimit = limit, Window = settings.Window, QueueLimit = 0 };
}
