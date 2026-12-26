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
    // TODO Lab 14 (7a): KEYS = queue (hash), last number, opened, over. ARGV[1] = customer.
    //   Return { number, value of "opened", 1 if "over" exists or 0 }. INCR only for a customer who has no number yet.
    private const string Join = "return redis.error_reply('TODO Lab 14 (7)')";

    public Task<QueuePlace> AskAsync(long customerId)
    {
        // TODO Lab 14 (7b): run Join. Over: SoldOut. Not opened (null): nobody gets in.
        //   Otherwise the door has let (seconds since "opened") * AdmitPerSecond people through. Who is behind that number waits; the others get IssuePass.
        throw new NotImplementedException("TODO Lab 14 (7)");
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
        // TODO Lab 14 (7c): a pass is "<unix seconds>.<signature>". Refuse anything that does not look like that, a wrong signature
        //   (CryptographicOperations.FixedTimeEquals, not ==) and a pass whose time is over.
        throw new NotImplementedException("TODO Lab 14 (7)");

    private string Sign(long customerId, long until) =>
        Convert.ToHexString(HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes($"{settings.Item}|{customerId}|{until}")));
}
