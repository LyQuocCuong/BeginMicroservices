namespace ShopFlow.Fulfilment;

/// <summary>
/// The times are part of the INPUT, not of the configuration: an order that is already waiting keeps the rules it started with.
/// </summary>
public sealed record FulfilmentPolicy(TimeSpan RemindAfter, TimeSpan Deadline, TimeSpan? CarrierHeartbeat, DateTimeOffset? ChargeNotBefore = null)
{
    public static readonly FulfilmentPolicy Standard = new(TimeSpan.FromDays(1), TimeSpan.FromDays(3), TimeSpan.FromSeconds(5));
}

/// <summary>Everything in here is stored in the history of the workflow and is visible in the web UI. No names, no ID card numbers.</summary>
public sealed record FulfilmentOrder(string OrderId, string Sku, int Quantity, decimal DownPayment, int Months, FulfilmentPolicy Policy)
{
    /// <summary>Paying in instalments needs a person who says yes.</summary>
    public bool NeedsApproval => Months > 0;
}

public sealed record Decision(bool Approved, string By);

public enum Stage { Reserving, WaitingForApproval, CheckingFraud, WaitingForBank, Charging, Shipping, Undoing, Done, Refused }

public sealed record FulfilmentStatus(Stage Stage, string? DecidedBy, string? Reason);

/// <param name="Tracking">Null when the order was refused.</param>
/// <param name="Reason">Null when the order was shipped.</param>
public sealed record FulfilmentResult(string? Tracking, string? Reason);
