namespace ShopFlow.Services;

/// <summary>
/// A team that reacts to orders. Delay stands for the slow part (card gateway, SMTP server); it is simulated.
/// The new team adds itself HERE, in its own code. Ordering is neither changed nor restarted.
/// </summary>
public sealed record Subscriber(string Role, TimeSpan Delay, Func<OrderPlaced, string> Result)
{
    public static readonly IReadOnlyList<Subscriber> All =
    [
        new("payment", TimeSpan.FromMilliseconds(120), o => o.Total > 10_000 ? "declined" : "approved"),
        new("notification", TimeSpan.FromMilliseconds(60), o => $"mail to {o.CustomerId}: {o.Lines.Count} product(s), {o.Total} USD"),
        new("loyalty", TimeSpan.FromMilliseconds(20), o => ((int)(o.Total / 10)).ToString()),
        new("fraud", TimeSpan.Zero, o => o.Total > 5_000 ? "review" : "ok"),
        // TODO Lab 08 (7): Analytics joins ("analytics", no delay). Its result is the number of units sold, as text.
    ];

    public static Subscriber Get(string role) =>
        All.SingleOrDefault(s => s.Role == role) ?? throw new ArgumentException($"unknown role '{role}'");
}
