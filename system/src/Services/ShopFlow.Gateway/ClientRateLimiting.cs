using System.Globalization;
using System.Threading.RateLimiting;
using StackExchange.Redis;

namespace ShopFlow.Gateway;

public sealed record RateLimitSettings
{
    public int WindowMs { get; init; } = 1000;
    public int AnonymousPermitLimit { get; init; } = 20;
    /// <summary>Used only while Redis is away: each replica then grants limit / Replicas.</summary>
    public int Replicas { get; init; } = 1;
    public int RedisDeadlineMs { get; init; } = 100;
}

public static class ClientRateLimiting
{
    public const string Policy = "per-client";   // the name used by the routes in appsettings.json

    public static void AddClientRateLimiting(this WebApplicationBuilder builder)
    {
        var settings = builder.Configuration.GetSection("RateLimiting").Get<RateLimitSettings>() ?? new RateLimitSettings();
        var redis = builder.Configuration.GetConnectionString("redis")
            ?? throw new InvalidOperationException("ConnectionStrings:redis is not configured. Start the system with the AppHost, or set ConnectionStrings__redis.");
        builder.Services.AddSingleton(settings);
        builder.Services.AddSingleton(_ => RedisCounter.Connect(redis));
        builder.Services.AddSingleton<RedisCounter>();

        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;   // the default is 503, which blames us
            options.OnRejected = async (context, _) =>
            {
                var wait = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter) ? retryAfter : TimeSpan.FromSeconds(1);
                context.HttpContext.Response.Headers.RetryAfter =
                    Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                await Results.Problem("Too many requests for this client.", statusCode: StatusCodes.Status429TooManyRequests)
                    .ExecuteAsync(context.HttpContext);
            };
            // One counter per client: a noisy partner uses up its own permits, not those of the others.
            options.AddPolicy(Policy, context => RateLimitPartition.Get<string>(context.Client().Id, _ => new RedisFixedWindowLimiter(
                context.RequestServices.GetRequiredService<RedisCounter>(), context.Client(), settings)));
        });
    }
}
