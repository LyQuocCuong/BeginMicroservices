namespace ShopFlow.FlashSale;

/// <summary>The versions of "sell one phone" that this lab compares.</summary>
public enum DeskKind { Naive, RowLock, Optimistic, Conditional, RedisLock, RedisLua, RedisTwoSteps }

/// <summary>Section "Sale" of the configuration.</summary>
public sealed class SaleSettings
{
    public required string Database { get; set; }
    public required string Redis { get; set; }
    public string Item { get; set; } = "iphone";
    public DeskKind Desk { get; set; } = DeskKind.RedisLua;

    /// <summary>Optimistic: how often one customer tries again after somebody else was faster.</summary>
    public int MaxAttempts { get; set; } = 10;

    /// <summary>RedisLock: the lock disappears after this time, even when its holder is still working.</summary>
    public TimeSpan Lease { get; set; } = TimeSpan.FromSeconds(2);
    /// <summary>RedisLock: how long a customer waits for the lock before "try again".</summary>
    public TimeSpan LockWait { get; set; } = TimeSpan.FromSeconds(3);
    /// <summary>RedisLock: PostgreSQL checks the fencing token. False only for Break and Fix.</summary>
    public bool Fencing { get; set; } = true;

    /// <summary>RedisLua: a message that nobody confirmed for this long is taken over by another worker.</summary>
    public TimeSpan ReclaimAfter { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>With a waiting room, buying needs a pass.</summary>
    public bool WaitingRoom { get; set; }
    public int AdmitPerSecond { get; set; } = 200;
    public TimeSpan PassLifetime { get; set; } = TimeSpan.FromMinutes(2);
    /// <summary>Signs the passes. All replicas need the same one; it comes from the environment, never from a file in Git.</summary>
    public string? PassKey { get; set; }

    /// <summary>Break and Fix: a step (see <see cref="SaleStep"/>) where this process dies, or stops for PauseFor. Once.</summary>
    public string? KillAt { get; set; }
    public string? PauseAt { get; set; }
    public TimeSpan PauseFor { get; set; } = TimeSpan.FromSeconds(4);
}
