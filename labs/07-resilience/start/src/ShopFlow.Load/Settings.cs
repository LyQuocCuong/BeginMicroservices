namespace ShopFlow.Load;

/// <summary>One experiment = one set of environment variables for the three services.</summary>
public static class Settings
{
    /// <summary>The shop on the Friday of the incident: no layer at all.</summary>
    public static Dictionary<string, string> Unprotected => new()
    {
        ["Web:BudgetMs"] = "0",
        ["Web:HedgeAfterMs"] = "0",
        ["Ordering:BudgetMs"] = "0",
        ["Ordering:HoldConnection"] = "true",
        ["Ordering:AcceptPending"] = "false",
        ["PaymentCall:AttemptTimeoutMs"] = "0",
        ["PaymentCall:Attempts"] = "1",
        ["PaymentCall:RetryBudget"] = "0",
        ["PaymentCall:MaxConcurrent"] = "0",
        ["PaymentCall:CircuitBreaker"] = "false",
        ["Payment:DropExpired"] = "false",
        ["Payment:MaxWaiting"] = "0",
    };

    private static readonly (string Name, (string Key, string Value)[] Adds)[] Layers =
    [
        ("0 nothing", []),
        ("1 + timeout budget", [("Web:BudgetMs", "2500"), ("Ordering:BudgetMs", "10000"), ("PaymentCall:AttemptTimeoutMs", "1000"), ("Payment:DropExpired", "true")]),
        ("2 + retry with budget", [("PaymentCall:Attempts", "3"), ("PaymentCall:RetryBudget", "0.1")]),
        ("3 + bulkhead", [("PaymentCall:MaxConcurrent", "15")]),
        ("4 + circuit breaker", [("PaymentCall:CircuitBreaker", "true")]),
        ("5 + load shedding", [("Payment:MaxWaiting", "20")]),
        ("6 + save first, pay later", [("Ordering:HoldConnection", "false"), ("Ordering:AcceptPending", "true")]),
    ];

    public static int LastLevel => Layers.Length - 1;
    public static string Name(int level) => Layers[level].Name;

    /// <summary>Layer <paramref name="level"/> and every layer below it.</summary>
    public static Dictionary<string, string> Level(int level) =>
        With(Unprotected, [.. Layers.Take(level + 1).SelectMany(l => l.Adds)]);

    public static Dictionary<string, string> With(Dictionary<string, string> settings, params (string Key, string Value)[] changes)
    {
        foreach (var (key, value) in changes) settings[key] = value;
        return settings;
    }

    /// <summary>Good intentions on every tier: 3 tries in Web, 3 in Ordering, 3 in Payment; nobody passes a deadline on.</summary>
    public static Dictionary<string, string> ThreeTiersRetry => With(Unprotected,
        ("Ordering:HoldConnection", "false"),
        ("CheckoutCall:Attempts", "3"), ("CheckoutCall:AttemptTimeoutMs", "4000"),
        ("PaymentCall:Attempts", "3"), ("PaymentCall:AttemptTimeoutMs", "1000"),
        ("Payment:ProviderAttempts", "3"));
}
