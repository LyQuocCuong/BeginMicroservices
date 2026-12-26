namespace ShopFlow.FlashSale.Desks;

public enum BuyOutcome
{
    /// <summary>The purchase is stored in PostgreSQL.</summary>
    Sold,
    /// <summary>Yours; the purchase reaches PostgreSQL a moment later.</summary>
    Reserved,
    SoldOut,
    /// <summary>One phone per customer. Also the answer to a retry of a purchase that worked.</summary>
    AlreadyBought,
    /// <summary>No decision: try again.</summary>
    Busy,
    /// <summary>The sale is not open, or closed for a check.</summary>
    Closed,
}

/// <summary>Sells one phone to one customer. Every version of the lab implements this.</summary>
public interface ISaleDesk
{
    Task<BuyOutcome> BuyAsync(long customerId, CancellationToken ct);
}

/// <summary>Named places in the code where a process can die or stop. Production does nothing there.</summary>
public interface ITrouble
{
    Task AtAsync(string step);
}

public static class SaleStep
{
    /// <summary>The stock has been read, nothing has been written.</summary>
    public const string BeforeWrite = "before-write";
    /// <summary>Everything is written, nothing is committed.</summary>
    public const string BeforeCommit = "before-commit";
    /// <summary>Redis has taken the phone off the stock, PostgreSQL knows nothing.</summary>
    public const string AfterDecrement = "after-decrement";
    /// <summary>The worker has received messages, PostgreSQL knows nothing.</summary>
    public const string BeforeStore = "before-store";
    /// <summary>The worker has written to PostgreSQL, Redis does not know.</summary>
    public const string BeforeAck = "before-ack";
}
