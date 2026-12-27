namespace ShopFlow.Slos;

/// <summary>A promise to the customer that can be counted: of all events, this part is good, over 30 days.</summary>
/// <param name="Name">The value of the label "slo" on the metric.</param>
/// <param name="Objective">0.999 means: 1 of 1,000 may go wrong.</param>
public sealed record Slo(string Name, string Promise, double Objective)
{
    public static readonly TimeSpan Period = TimeSpan.FromDays(30);

    public static readonly Slo Checkout = new("checkout", "A checkout gets a good answer within 1 second", 0.999);
    public static readonly Slo Confirmation = new("confirmation", "An order is confirmed or refused within 2 minutes", 0.99);
    public static readonly IReadOnlyList<Slo> All = [Checkout, Confirmation];

    /// <summary>The part that may go wrong. 100% is never the goal: then there would be nothing left to spend on change.</summary>
    public double ErrorBudget => 1 - Objective;

    /// <summary>How long a total outage may last until the budget of the whole period is gone.</summary>
    public TimeSpan TotalOutageAllowed => TimeSpan.Zero;                              // TODO Lab 21 (4)

    /// <summary>1 = the budget lasts exactly 30 days. 10 = it is gone after 3.</summary>
    public double BurnRate(double errorRatio) => 0;                                  // TODO Lab 21 (4)

    /// <summary>The part of the budget that is gone after so many errors for so long. 1 = all of it.</summary>
    public double BudgetSpent(double errorRatio, TimeSpan duration) => 0;            // TODO Lab 21 (4)
}

/// <summary>
/// Tell me when this part of the budget is gone within the long window, and only as long as it goes on (short window).
/// </summary>
/// <param name="Severity">"page" wakes somebody up. "ticket" waits until the morning.</param>
public sealed record BurnAlert(string Severity, TimeSpan Long, TimeSpan Short, double BudgetShare)
{
    /// <summary>The four from the Google SRE workbook. A good start, not a law of nature.</summary>
    public static readonly IReadOnlyList<BurnAlert> All =
    [
        new("page",   TimeSpan.FromHours(1), TimeSpan.FromMinutes(5),  0.02),
        new("page",   TimeSpan.FromHours(6), TimeSpan.FromMinutes(30), 0.05),
        new("ticket", TimeSpan.FromDays(1),  TimeSpan.FromHours(2),    0.10),
        new("ticket", TimeSpan.FromDays(3),  TimeSpan.FromHours(6),    0.10),
    ];

    /// <summary>The burn rate that spends <see cref="BudgetShare"/> within the long window: 2% in one hour is 14.4.</summary>
    public double Threshold => 0;                                                    // TODO Lab 21 (4)

    /// <summary>How long errors like these go on until the alert fires, after a time without errors. Null: it never fires.</summary>
    // TODO Lab 21 (4): which part of the long window must be bad, so that its average reaches the limit? More than all of it: null.
    public TimeSpan? TimeToFire(Slo slo, double errorRatio) => null;
}
