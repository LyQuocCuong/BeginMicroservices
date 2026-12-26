using ShopFlow.FlashSale.Desks;
using StackExchange.Redis;

namespace ShopFlow.FlashSale.Handover;

/// <summary>
/// Carries purchases from the Redis stream to PostgreSQL. A worker that dies in between leaves its
/// messages in the list of pending entries, and another worker takes them over.
/// </summary>
public sealed class OrderHandover(IConnectionMultiplexer redis, SaleKeys keys, SaleDatabase database, ITrouble trouble)
{
    public const string Group = "postgres";
    private const int Batch = 200;

    /// <summary>One name per process: two workers with the same name would share one list of pending entries.</summary>
    private readonly string _me = $"{Environment.MachineName}-{Guid.NewGuid():N}";

    /// <summary>Messages that nobody has received yet.</summary>
    public Task<int> MoveNewAsync(CancellationToken ct) =>
        // TODO Lab 14 (5a): StreamReadGroupAsync for Group and _me, at most Batch new messages, then StoreAsync.
        throw new NotImplementedException("TODO Lab 14 (5)");

    /// <summary>Messages that a worker received at least this long ago and never confirmed, its own ones included.</summary>
    public Task<int> MoveAbandonedAsync(TimeSpan idle, CancellationToken ct) =>
        // TODO Lab 14 (5b): StreamAutoClaimAsync does both: it finds them and makes them ours. Then the same StoreAsync.
        throw new NotImplementedException("TODO Lab 14 (5)");

    private Task<int> StoreAsync(StreamEntry[] entries, CancellationToken ct)
    {
        // TODO Lab 14 (5c): two things to do: database.StorePurchasesAsync and StreamAcknowledgeAsync. In which order, if the process may die in between?
        //   Trouble steps: BeforeStore before the first one, BeforeAck before the second one. Return the number of messages; nothing to do for none.
        throw new NotImplementedException("TODO Lab 14 (5)");
    }

    /// <summary>Everything that is in the stream, whoever holds it. Safe next to a running worker, because storing twice changes nothing.</summary>
    public async Task DrainAsync(CancellationToken ct)
    {
        while (await MoveNewAsync(ct) + await MoveAbandonedAsync(TimeSpan.Zero, ct) > 0) { }
    }

    /// <summary>From the beginning of the stream ("0-0"), not from now: a purchase may already be waiting.</summary>
    public async Task EnsureGroupAsync()
    {
        try { await redis.GetDatabase().StreamCreateConsumerGroupAsync(keys.Orders, Group, StreamPosition.Beginning, createStream: true); }
        catch (RedisServerException ex) when (ex.Message.StartsWith("BUSYGROUP", StringComparison.Ordinal)) { }
    }
}
