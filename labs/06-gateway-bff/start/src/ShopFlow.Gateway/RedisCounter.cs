using System.Diagnostics;
using StackExchange.Redis;

namespace ShopFlow.Gateway;

public readonly record struct WindowCount(long Count, TimeSpan ResetsIn);

/// <summary>One counter per client and window, shared by all gateway replicas.</summary>
public sealed class RedisCounter(IConnectionMultiplexer redis, RateLimitSettings settings, ILogger<RedisCounter> log)
{
    // TODO Lab 06 (6): count this request and return { count, milliseconds until the window ends }. KEYS[1] is the counter of
    // the client, ARGV[1] the window in ms. INCR and PEXPIRE belong in ONE script, and a counter must never be left
    // without an expiry, not even one that was already there without it (PTTL answers -1 for such a key).
    private const string CountScript = """
        return redis.error_reply('TODO Lab 06 (6)')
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
        // TODO Lab 06 (7): this waits as long as the client library likes (5 seconds) and then fails the customer's request.
        // Wait at most settings.RedisDeadlineMs. On a RedisException or a timeout return null; after FailuresBeforePause
        // failures in a row also set _pausedUntil (now + RetryTicks), so that not every request pays the deadline. The first
        // success ends the pause and resets _failures. Log both changes once.
        var result = await redis.GetDatabase()
            .ScriptEvaluateAsync(CountScript, [settings.KeyPrefix + clientId], [settings.WindowMs]);
        var values = (long[])result!;
        return new(values[0], TimeSpan.FromMilliseconds(values[1]));
    }

    private long RetryTicks => settings.RedisRetryMs * Stopwatch.Frequency / 1000;

    // While Redis is away one request per second tries it. All others skip it, so they do not each wait for the deadline.
    private bool MayProbe(long pausedUntil)
    {
        var now = Stopwatch.GetTimestamp();
        return now >= pausedUntil && Interlocked.CompareExchange(ref _pausedUntil, now + RetryTicks, pausedUntil) == pausedUntil;
    }
}
