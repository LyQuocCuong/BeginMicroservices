using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using StackExchange.Redis;

namespace ShopFlow.FlashSale;

/// <param name="Ahead">How many people are still in front.</param>
/// <param name="Pass">Not null: go and buy, and show this.</param>
public sealed record QueuePlace(long Number, long Ahead, string? Pass, bool SoldOut);

/// <summary>
/// A line in front of the shop. Everybody gets a number, and the door lets a fixed number of people per second through. Standing in line costs one
/// small Redis command per question, not a database connection.
/// </summary>
public sealed class WaitingRoom(IConnectionMultiplexer redis, SaleKeys keys, SaleSettings settings, TimeProvider clock)
{
    private readonly byte[] _key = settings.PassKey is { Length: > 0 } key ? Encoding.UTF8.GetBytes(key) : RandomNumberGenerator.GetBytes(32);

    /// <summary>The first question takes a number. Asking again gives the same number, so pressing F5 neither helps nor hurts.</summary>
    private const string Join = """
        local number = redis.call('HGET', KEYS[1], ARGV[1])
        if not number then
            number = redis.call('INCR', KEYS[2])
            redis.call('HSET', KEYS[1], ARGV[1], number)
        end
        return { tonumber(number), redis.call('GET', KEYS[3]), redis.call('EXISTS', KEYS[4]) }
        """;

    public async Task<QueuePlace> AskAsync(long customerId)
    {
        var answer = (RedisResult[])(await redis.GetDatabase().ScriptEvaluateAsync(Join, [keys.Queue, keys.QueueLast, keys.QueueOpened, keys.QueueOver], [customerId]))!;
        var number = (long)answer[0];
        if ((int)answer[2] == 1) return new(number, 0, null, SoldOut: true);
        if (answer[1].IsNull) return new(number, number, null, SoldOut: false);   // not open yet

        var seconds = (clock.GetUtcNow() - DateTimeOffset.FromUnixTimeMilliseconds((long)answer[1])).TotalSeconds;
        var ahead = Math.Max(0, number - (long)(seconds * settings.AdmitPerSecond));
        return new(number, ahead, ahead == 0 ? IssuePass(customerId) : null, SoldOut: false);
    }

    /// <summary>Everybody who is still in line can go home.</summary>
    public Task SoldOutAsync() => redis.GetDatabase().StringSetAsync(keys.QueueOver, 1);

    private string IssuePass(long customerId)
    {
        var until = clock.GetUtcNow().Add(settings.PassLifetime).ToUnixTimeSeconds();
        return $"{until}.{Sign(customerId, until)}";
    }

    /// <summary>Checked without Redis and without a database: the most expensive thing about a visitor without a pass is this method.</summary>
    public bool IsValid(string? pass, long customerId) =>
        pass?.Split('.') is [var time, var signature]
        && long.TryParse(time, NumberStyles.None, CultureInfo.InvariantCulture, out var until)
        && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(signature), Encoding.ASCII.GetBytes(Sign(customerId, until)))
        && clock.GetUtcNow().ToUnixTimeSeconds() < until;

    private string Sign(long customerId, long until) =>
        Convert.ToHexString(HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes($"{settings.Item}|{customerId}|{until}")));
}
