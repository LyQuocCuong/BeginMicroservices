using System.Diagnostics;
using StackExchange.Redis;

namespace ShopFlow.Gateway;

public readonly record struct WindowCount(long Count, TimeSpan ResetsIn);

/// <summary>One counter per client and window, shared by all gateway replicas.</summary>
public sealed class RedisCounter(IConnectionMultiplexer redis, RateLimitSettings settings, ILogger<RedisCounter> log)
{
    // Redis runs a script as one step, so no replica can count between INCR and PEXPIRE. A key without an expiry would
    // lock its client out for good; checking PTTL instead of "count == 1" also repairs such a key if one ever exists.
    private const string CountScript = """
        local count = redis.call('INCR', KEYS[1])
        local ttl = redis.call('PTTL', KEYS[1])
        if ttl < 0 then
          redis.call('PEXPIRE', KEYS[1], ARGV[1])
          ttl = tonumber(ARGV[1])
        end
        return { count, ttl }
        """;

    private const int FailuresBeforePause = 3;   // one slow answer is a hiccup, not an outage

    private int _failures;       // in a row
    private long _pausedUntil;   // 0 while Redis is healthy

    public static ConfigurationOptions Options(string connectionString)
    {
        var options = ConfigurationOptions.Parse(connectionString);
        options.AbortOnConnectFail = false;              // the gateway starts, and keeps trying, while Redis is away
        options.BacklogPolicy = BacklogPolicy.FailFast;  // no connection: say so now instead of queueing the command
        options.ConnectRetry = 1;
        options.ConnectTimeout = 1000;
        return options;
    }

    /// <returns>null when Redis cannot answer in time. The caller decides what that means.</returns>
    public async ValueTask<WindowCount?> TryCountAsync(string clientId, CancellationToken ct)
    {
        var pausedUntil = Volatile.Read(ref _pausedUntil);
        if (pausedUntil != 0 && !MayProbe(pausedUntil)) return null;
        try
        {
            // The deadline is ours: the client library checks its own timeout (5 s by default) only about once a second.
            var result = await redis.GetDatabase()
                .ScriptEvaluateAsync(CountScript, [settings.KeyPrefix + clientId], [settings.WindowMs])
                .WaitAsync(TimeSpan.FromMilliseconds(settings.RedisDeadlineMs), ct);
            Volatile.Write(ref _failures, 0);
            if (Interlocked.Exchange(ref _pausedUntil, 0) != 0) log.LogInformation("Redis is back: shared limits again");
            var values = (long[])result!;
            return new(values[0], TimeSpan.FromMilliseconds(values[1]));
        }
        catch (Exception e) when (e is RedisException or TimeoutException)
        {
            if (Interlocked.Increment(ref _failures) >= FailuresBeforePause
                && Interlocked.Exchange(ref _pausedUntil, Stopwatch.GetTimestamp() + RetryTicks) == 0)
                log.LogWarning("Redis does not answer ({Reason}): local limits until it is back", e.GetType().Name);
            return null;
        }
    }

    private long RetryTicks => settings.RedisRetryMs * Stopwatch.Frequency / 1000;

    // While Redis is away one request per second tries it. All others skip it, so they do not each wait for the deadline.
    private bool MayProbe(long pausedUntil)
    {
        var now = Stopwatch.GetTimestamp();
        return now >= pausedUntil && Interlocked.CompareExchange(ref _pausedUntil, now + RetryTicks, pausedUntil) == pausedUntil;
    }
}
