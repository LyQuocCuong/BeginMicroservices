using ShopFlow.FlashSale.Desks;
using StackExchange.Redis;

namespace ShopFlow.FlashSale.Handover;

/// <summary>
/// Carries purchases from the Redis stream to PostgreSQL: read, store, and only then confirm (XACK). A worker that dies in between leaves its
/// messages in the list of pending entries, and another worker takes them over.
/// </summary>
public sealed class OrderHandover(IConnectionMultiplexer redis, SaleKeys keys, SaleDatabase database, ITrouble trouble)
{
    public const string Group = "postgres";
    private const int Batch = 200;

    /// <summary>One name per process: two workers with the same name would share one list of pending entries.</summary>
    private readonly string _me = $"{Environment.MachineName}-{Guid.NewGuid():N}";

    /// <summary>Messages that nobody has received yet.</summary>
    public async Task<int> MoveNewAsync(CancellationToken ct) =>
        await StoreAsync(await redis.GetDatabase().StreamReadGroupAsync(keys.Orders, Group, _me, StreamPosition.NewMessages, Batch), ct);

    /// <summary>Messages that a worker received at least this long ago and never confirmed, its own ones included.</summary>
    public async Task<int> MoveAbandonedAsync(TimeSpan idle, CancellationToken ct) =>
        await StoreAsync((await redis.GetDatabase().StreamAutoClaimAsync(keys.Orders, Group, _me, (long)idle.TotalMilliseconds, "0-0", Batch)).ClaimedEntries, ct);

    private async Task<int> StoreAsync(StreamEntry[] entries, CancellationToken ct)
    {
        if (entries.Length == 0) return 0;
        await trouble.AtAsync(SaleStep.BeforeStore);
        await database.StorePurchasesAsync([.. entries.Select(entry => (long)entry["customer"])], ct);
        await trouble.AtAsync(SaleStep.BeforeAck);
        await redis.GetDatabase().StreamAcknowledgeAsync(keys.Orders, Group, [.. entries.Select(entry => entry.Id)]);
        return entries.Length;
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
